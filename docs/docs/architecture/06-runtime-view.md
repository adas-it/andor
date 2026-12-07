# 6. Runtime View

Four scenarios cover the mechanisms that matter: a synchronous authenticated write, the actor
load-then-serve lifecycle, the cross-module event flow at signup, and an outbound notification.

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

## 6.5 Error & recovery behaviour

| Situation | Behaviour |
|---|---|
| Domain rule violated | `Notification` / `DomainErrorCode` → `ApplicationResult` errors → `400/404` with `TraceId`. No exception, no partial write. |
| Unexpected exception | `GlobalExceptionHandlerMiddleware` → `500` `DefaultResponse` with `TraceId`; details logged, not leaked. |
| Outbox message send fails | Row stays pending; `OutboxDispatcher` retries it after a growing wait (5 s up to 8 h), 10 attempts in all. When the broker cannot be reached, publishing pauses 10 s at a time (circuit breaker). |
| Consumer processing fails | Message abandoned → Service Bus redelivers, then dead-letters per its policy. |
| Service restart | Actors are re-created lazily and reload from the repository on first command; EF migrations are applied on start. |
