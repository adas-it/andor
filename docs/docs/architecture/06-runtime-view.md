# 6. Runtime View

This chapter traces **how Andor's services talk to each other** — first as a system-wide
communication map, then scenario by scenario across synchronous HTTP, Akka actors, Azure Service
Bus, SignalR, and ConfigVault bootstrap.

## 6.0 Service-to-service communication map

Andor combines **three communication styles**, each chosen for a specific role:

- **Synchronous HTTP (solid arrows)** — user-facing requests through YARP, authorization/membership
  checks against `accounts-api`, live read enrichment (`goals-service` → `assets-service`,
  `accounts-api` → `user-service`), and startup secret bootstrap from `configvault-service`.
- **Asynchronous messaging via Azure Service Bus (dashed arrows)** — transactional Outbox events
  for cross-slice fan-out (`andor-accounts-events`, `andor-users-events`,
  `andor-subscriptions-events`, `andor-audit`) and single-purpose command queues
  (`request-user-provisioning`, `request-identity-user`, `request-account-creation`,
  `request-notification`, `send-communication`).
- **Real-time push (WebSocket / SignalR)** — live account updates (`/ws` on `accounts-api`),
  real-time account messaging (`chat-api` SignalR hub), and streaming responses from Larito AI.

```mermaid
flowchart LR
    CLI["Clients<br/>(Kenobi · Thrawn · MCP)"] -->|"HTTPS / WS / SignalR"| RP["reverse-proxy (YARP)"]

    subgraph Direct["Synchronous HTTP dependencies"]
      RP --> ACC["accounts-api"] & AST["assets-service"] & GOL["goals-service"] & TSK["tasks-service"] & CHT["chat-api"] & SUB["subscriptions-api"] & ONB["onboarding-api"] & USV["user-service"] & IDP["user-identity"] & COM["communications-api"] & CV["configvault-service"]

      GOL -->|"HTTP: funding balances"| AST
      GOL & AST & TSK & CHT -->|"HTTP: authz & movements"| ACC
      ACC -->|"HTTP: UsersDirectory"| USV
      ONB -->|"HTTP: signup / token / invite / notify"| USV & IDP & ACC & COM
    end

    CV -.->|"startup GET /v1/vault/bootstrap"| ACC & AST & GOL & TSK & CHT & SUB & ONB & USV & IDP & COM

    subgraph Bus["Azure Service Bus (Async Topics & Queues)"]
      T_ACC(["topic: andor-accounts-events"])
      T_USR(["topic: andor-users-events"])
      T_SUB(["topic: andor-subscriptions-events"])
      T_AUD(["topic: andor-audit"])
      Q_PROV(["queues: request-user-provisioning<br/>request-identity-user<br/>request-account-creation"])
      Q_NOT(["queues: request-notification<br/>send-communication"])
    end

    ACC -.-> T_ACC
    T_ACC -.-> AST & GOL & TSK & CHT & ACC
    USV -.-> T_USR
    T_USR -.-> COM & ONB & ACC
    SUB -.-> T_SUB
    T_SUB -.-> ACC
    CV -.-> T_AUD
    ONB & USV -.-> Q_PROV
    Q_PROV -.-> USV & IDP & ACC
    ONB & IDP & CV & ACC -.-> Q_NOT
    Q_NOT -.-> COM
    COM -.-> FN["andor-communications-external<br/>(Azure Function → SMTP)"]
```

## 6.1 Synchronous authenticated command (e.g. create an account category)

```mermaid
sequenceDiagram
    autonumber
    participant C as Client
    participant RP as YARP proxy
    participant Ctrl as Controller : BaseController
    participant Svc as *CommandsService
    participant Mgr as *ManagerActor
    participant Act as *Actor (Ready)
    participant Repo as ICommands*Repository
    participant DB as DbContext + Outbox

    C->>RP: POST /accounts/v1/... (Bearer JWT)
    RP->>Ctrl: forward, strip "/accounts"
    Ctrl->>Ctrl: JWT validated; ICurrentUserService resolves user
    Ctrl->>Svc: MapToCommand(*Input)
    Svc->>Mgr: Ask(command : ICommands<TId>)
    Mgr->>Act: forward (child by aggregate id)
    Act->>Act: apply domain behaviour → DomainResult
    alt domain rules satisfied
        Act->>Repo: persist aggregate
        Repo->>DB: SaveChanges (aggregate + OutboxMessage, one tx)
        Act-->>Svc: ApplicationResult<T>.Success(data)
        Svc-->>Ctrl: ApplicationResult<T>
        Ctrl-->>C: 200/201 DefaultResponse<T> { data, traceId }
    else notification (expected failure)
        Act-->>Svc: ApplicationResult<T> with errors
        Svc-->>Ctrl: ApplicationResult<T>
        Ctrl-->>C: 400/404 DefaultResponse<T> { errors, traceId }
    end
```

Key points: the controller never builds status codes by hand (`BaseController.Result` does the
mapping); expected failures travel as data, not exceptions; the aggregate and its outbox message
commit together.

## 6.2 Actor lifecycle — load then serve

```mermaid
sequenceDiagram
    autonumber
    participant Svc as *CommandsService
    participant Mgr as *ManagerActor
    participant Act as *Actor
    participant Scope as IServiceScope (transient)
    participant Repo as ICommands*Repository

    Svc->>Mgr: Ask(MutateCommand{ Id = X })
    Mgr->>Act: ActorOf(name = X) if absent, then forward
    Note over Act: state = Loading
    Act->>Act: Stash(MutateCommand)
    Act->>Act: Self ! Preload
    Act->>Scope: CreateScope()
    Scope->>Repo: GetById(X)
    Repo-->>Act: aggregate (or null)
    Act->>Act: Become(Ready); Stash.UnstashAll()
    Note over Act: Loading also handles CreateXCommand directly
    Act->>Act: process MutateCommand in Ready
```

One `*Actor` instance per aggregate id means **all commands for that aggregate are serialized** —
no optimistic-concurrency retries, no distributed lock. State is held in memory only after a
successful load; a fresh DI scope per load keeps the `DbContext` short-lived.

## 6.3 Cross-module flow — signup provisions user, identity + account

```mermaid
sequenceDiagram
    autonumber
    participant V as Visitor
    participant ONB as onboarding-api
    participant OBX as Outbox + Dispatcher
    participant SB as Azure Service Bus
    participant USV as users-service<br/>(Andor.Users.Service)
    participant IDP as users-api<br/>(Identity, Andor.Identity.Service)
    participant ACC as accounts-api
    participant COM as communications-api

    V->>ONB: POST /onboarding/start { name, email }
    ONB->>ONB: SignupActor generates 6-digit code
    ONB->>OBX: persist SignupRequest + OutboxMessage(SignupCodeGenerated)
    OBX->>SB: relay SignupCodeGenerated
    SB->>COM: request-notification (RequestNotificationInput)
    COM->>V: e-mail with code (SMTP, via send-communication)

    V->>ONB: POST /onboarding/verify { email, code, password }
    ONB->>ONB: validate code; issue password setup ticket
    ONB->>OBX: persist verified state + OutboxMessage(SignupVerifiedDomainEvent)
    OBX->>SB: relay SignupVerifiedDomainEvent on user-verified-events
    SB->>ONB: UserProvisioningRequestConsumer
    ONB->>SB: request-user-provisioning (queue)
    SB->>USV: UserProvisioningRequestedConsumer → create User
    USV->>USV: persist User + OutboxMessage(UserCreatedDomainEvent)
    par orchestrated by Users.Service
        USV->>SB: request-identity-user (queue)
        SB->>IDP: IdentityProvisioningConsumer → create credentials
    and
        USV->>SB: request-account-creation (queue)
        SB->>ACC: AccountProvisioningConsumer → create first account
    end
    USV->>SB: relay UserCreatedDomainEvent on andor-users-events
    par fan-out, same event
        SB->>COM: RecipientSyncConsumer → upsert Recipient projection
    and
        SB->>ONB: UserCreatedConsumer → request welcome e-mail
        ONB->>SB: request-notification (UserId only)
        SB->>COM: RequestNotificationConsumer → enrich from Recipient, send
    end
```

Onboarding only owns the signup; the **Users module owns the User** and orchestrates Identity and
Accounts provisioning through dedicated single-purpose queues. Everything that reacts to "a user
now exists" (the Recipient projection, the welcome e-mail) subscribes to `UserCreatedDomainEvent`
on `andor-users-events` rather than to the signup being verified, so it never runs for a signup
whose User failed to be created. The welcome request can reach Communications before the
Recipient projection is written; `RequestNotificationConsumer` abandons it and Service Bus
retries. Consumers must be **idempotent** (at-least-once delivery). No password travels on the bus.

## 6.4 Outbound notification — request to delivery

```mermaid
sequenceDiagram
    autonumber
    participant Mod as Any module (e.g. Onboarding)
    participant Req as Service Bus queue<br/>request-notification
    participant RCons as RequestNotificationConsumer<br/>(Andor.Communications.Service)
    participant Rec as Recipient projection
    participant Send as Service Bus queue<br/>send-communication
    participant Fn as SendCommunicationFunction<br/>(Andor.Communications.External)
    participant P as SMTP

    Mod->>Req: RequestNotificationInput { Type, UserId | RecipientEmail, Values }
    RCons->>Rec: enrich e-mail, language and name from UserId; gate Marketing on consent
    alt accepted
        RCons->>Send: NotificationId (through the Communications outbox)
        RCons->>Req: CompleteMessageAsync
        Fn->>P: dispatch pending channel deliveries
        Fn->>Send: CompleteMessageAsync (abandon when a delivery fails)
    else recipient not synced yet
        RCons->>Req: AbandonMessageAsync (Service Bus retries)
    else any other failure
        RCons->>Req: DeadLetterMessageAsync
    end
```

See the [Communications domain page](../domains/communications.md) for notification types and templates.

## 6.5 Startup & secret bootstrap (`configvault-service`)

No service stores secrets in `appsettings*.json`. Every service authenticates to
`configvault-service` at startup before initializing EF Core, Service Bus, or JWT middleware.

```mermaid
sequenceDiagram
    autonumber
    participant Svc as Any Service<br/>(e.g. accounts-api)
    participant CV as configvault-service
    participant DB as ConfigVault DB + Outbox
    participant SB as Azure Service Bus<br/>(andor-audit)

    Svc->>CV: GET /v1/vault/bootstrap (Bearer cv1.<id>.<random>)
    CV->>DB: validate token hash, load assigned SecretVersions + persist VaultAuditEvent
    CV->>CV: decrypt values with ASP.NET Data Protection key ring
    CV-->>Svc: { "ConnectionStrings:...", "ServiceBus:...", ... }
    Svc->>Svc: inject into IConfiguration & start web host
    DB->>SB: OutboxDispatcher relays VaultAuditEvent (no secret values)
```

## 6.6 Planning v2 flow (`goals-service` ↔ `assets-service` ↔ `tasks-service` ↔ `accounts-api`)

Planning spans four cooperating slices without duplicating ownership: **Budget** owns actual cash
movements, **Assets** owns wealth items and valuations, **Goals** owns targets and progress, and
**Tasks** owns future obligations, reserves, and recurrence.

```mermaid
sequenceDiagram
    autonumber
    participant UI as Kenobi Web SPA
    participant GOL as goals-service
    participant AST as assets-service
    participant TSK as tasks-service
    participant ACC as accounts-api
    participant SB as Azure Service Bus<br/>(andor-accounts-events)

    Note over UI,AST: 1. Goal progress computation
    UI->>GOL: GET /goals/{goalId}
    GOL->>ACC: verify membership & read linked movement totals
    GOL->>AST: POST /assets/batch (funding asset balances)
    AST-->>GOL: current valuations & balances
    GOL-->>UI: GoalDetailOutput (progress %, paceStatus)

    Note over UI,ACC: 2. Paying a financial task creates/settles a Budget movement
    UI->>TSK: POST /tasks/{taskId}/pay { amount, date, paymentMethodId }
    TSK->>ACC: verify permission & create/settle FinancialMovement
    ACC-->>TSK: movementId
    TSK->>TSK: mark task paid & spawn next occurrence (if recurring)
    TSK-->>UI: PayTaskOutput { task, nextTask }

    Note over ACC,TSK: 3. Asynchronous consistency when Budget changes
    ACC->>SB: MovementDeleted / AccountUpdated (via Outbox)
    par fan-out to planning slices
        SB->>TSK: AccountsEventsConsumer clears ExpectedMovementId
    and
        SB->>AST: AccountsEventsConsumer reconciles references
    and
        SB->>GOL: AccountsEventsConsumer reconciles references
    end
```

## 6.7 Real-time account chat & Larito AI assistant

```mermaid
sequenceDiagram
    autonumber
    participant U1 as Member A (Kenobi)
    participant U2 as Member B (Kenobi)
    participant RP as reverse-proxy (YARP)
    participant CHT as chat-api (REST + SignalR)
    participant ACC as accounts-api (+ Larito AI)
    participant LLM as LLM Provider

    Note over U1,CHT: Real-time account chat
    U1->>RP: POST /chat/v1/accounts/{id}/messages (or SignalR invoke)
    RP->>CHT: forward
    CHT->>ACC: verify account membership (& optional movement link)
    CHT->>CHT: persist message
    CHT-->>U1: 200 OK
    CHT-->>U2: SignalR push (new message)

    Note over U1,LLM: Conversational AI assistant (Larito)
    U1->>RP: POST /accounts/v1/.../assistant/chat
    RP->>ACC: forward (ActivityTimeout = 3m30s)
    ACC->>LLM: prompt + account financial context
    LLM-->>ACC: streamed answer / draft suggestions
    ACC-->>U1: response + saved session/drafts
```

## 6.8 Subscriptions & entitlements enforcement

Per [ADR-0010](adr/0010-plans-entitlements-and-account-permissions.md), subscription plans are
never stored in JWT claims. Instead, `subscriptions-api` owns billing state and publishes
entitlement changes asynchronously.

```mermaid
sequenceDiagram
    autonumber
    participant SUB as subscriptions-api
    participant SB as Azure Service Bus<br/>(andor-subscriptions-events)
    participant ACC as accounts-api<br/>(EntitlementsSyncConsumer)
    participant SLICE as Planning Slice<br/>(assets / goals / tasks)

    SUB->>SB: SubscriptionEntitlementsChanged (via Outbox)
    SB->>ACC: EntitlementsSyncConsumer updates account entitlement snapshot
    SLICE->>ACC: check account permissions & effective plan limits
    alt within limit
        SLICE->>SLICE: allow create (Asset / Goal / Task)
    else limit reached
        SLICE-->>SLICE: return PlanLimitReached (6003 / 6103 / 6203)
    end
```

## 6.9 Azure Service Bus topology matrix

| Channel | Kind | Producer(s) | Consumer(s) | Purpose |
|---|---|---|---|---|
| `andor-accounts-events` | Topic | `accounts-api` | `accounts-api` (`AccountCreatedConsumer`, `AccountEventConsumers`, `CashFlowProjectionConsumer`), `assets-service`, `goals-service`, `tasks-service`, `chat-api` | Default account seeding, CashFlow projection, and cross-slice consistency on account/movement changes. |
| `andor-users-events` | Topic | `user-service` | `communications-api` (`RecipientSyncConsumer`), `accounts-api` (`MemberProfileSyncConsumer`), `onboarding-api` (`UserCreatedConsumer`) | Sync user profile/recipient projections and trigger welcome e-mails. |
| `andor-subscriptions-events` | Topic | `subscriptions-api` | `accounts-api` (`EntitlementsSyncConsumer`) | Synchronize plan features and usage limits. |
| `andor-audit` | Topic | `configvault-service`, `user-identity` | `user-identity` (`IdentityAuditConsumer`) & audit sinks | Immutable security and secret-access audit trail. |
| `user-verified-events` | Topic | `onboarding-api` | `onboarding-api` (`UserProvisioningRequestConsumer`) | Bridges signup verification to user provisioning. |
| `request-user-provisioning` | Queue | `onboarding-api` | `user-service` (`UserProvisioningRequestedConsumer`) | Asynchronous user creation command (complementing sync HTTP). |
| `request-identity-user` | Queue | `user-service` | `user-identity` (`IdentityProvisioningConsumer`) | Provision OpenIddict/ASP.NET Identity credentials for a new user. |
| `request-account-creation` | Queue | `user-service` | `accounts-api` (`AccountProvisioningConsumer`) | Provision a new user's initial personal budget account. |
| `request-notification` | Queue | `onboarding-api`, `user-identity`, `configvault-service`, `accounts-api` | `communications-api` (`RequestNotificationConsumer`) | Request an outbound notification by type + dynamic values. |
| `send-communication` | Queue | `communications-api` | `andor-communications-external` (`SendCommunicationFunction`) | Deliver rendered e-mail/channel payloads via SMTP. |

## 6.10 Error & recovery behaviour

| Situation | Behaviour |
|---|---|
| Domain rule violated | `Notification` / `DomainErrorCode` → `ApplicationResult` errors → `400/403/404/409` with `TraceId`. No exception, no partial write. |
| Unexpected exception | `GlobalExceptionHandlerMiddleware` → `500` `DefaultResponse` with `TraceId`; details logged, not leaked. |
| Outbox message send fails | Row stays pending; `OutboxDispatcher` retries it after a growing wait (5 s up to 8 h), 10 attempts in all. When the broker cannot be reached, publishing pauses 10 s at a time (circuit breaker). |
| Consumer processing fails | Message abandoned → Service Bus redelivers, then dead-letters per its policy. |
| Service restart | ConfigVault reloads secrets via `AddConfigVaultAsync()`; actors are re-created lazily and reload from the repository on first command; EF migrations are applied on start. |
