# 5. Building Block View

## 5.1 Level 1 — the system as modules

Andor is a **microservices monorepo**. Business capabilities are implemented as **vertical slices**
hosted by independently **deployable services**; a **reverse proxy** is the single ingress;
**Foundation/Shared** libraries are shared across services within the monorepo.

```mermaid
flowchart TB
    RP["Reverse Proxy (YARP)<br/><i>Andor.Admin.ReverseProxy.Yarp</i>"]

    subgraph Core["Core & Planning Services"]
      direction LR
      ACC["accounts-api<br/><i>Budget · Lemi AI · MCP</i>"]
      AST["assets-service<br/><i>Assets · Brokers · Holdings</i>"]
      GOL["goals-service<br/><i>Goals · Projects</i>"]
      TSK["tasks-service<br/><i>Tasks · Plan Calendar</i>"]
      CHT["chat-api<br/><i>Account Chat + SignalR</i>"]
    end

    subgraph Platform["Identity, Users, Growth & Ops Services"]
      direction LR
      IDP["user-identity<br/><i>OpenIddict OAuth2/OIDC</i>"]
      USV["user-service<br/><i>Profiles · Provisioning</i>"]
      ONB["onboarding-api<br/><i>Public Signup</i>"]
      SUB["subscriptions-api<br/><i>Plans · Entitlements</i>"]
      COM["communications-api<br/><i>Rules · Templates</i>"]
      FN["communications-external<br/><i>Azure Function (SMTP)</i>"]
      CV["configvault-service<br/><i>Encrypted Secrets</i>"]
    end

    subgraph Shared["Foundation / Shared (libraries)"]
      direction LR
      FD["Foundation.Domain<br/>SeedWork, DomainResult, VOs"]
      FA["Foundation.Application<br/>ApplicationResult, ICommands, Tenant"]
      FI["Foundation.Infrastructure<br/>EF helpers, Outbox, Service Bus"]
      FAPI["Foundation.Api<br/>BaseController"]
      AUTH["AuthorizationDomain<br/>CurrentUser, Permissions, Entitlements"]
      CVCLI["ConfigVault.Client<br/>AddConfigVaultAsync()"]
    end

    SB[("Azure Service Bus<br/>Topics & Queues")]
    DB[("SQL Server<br/>schema per module")]

    RP --> Core & Platform
    CV -.->|"startup secrets bootstrap"| Core & IDP & USV & ONB & SUB & COM
    Core & Platform --> Shared
    Core & Platform --> DB
    Core & Platform <--> SB
    SB --> FN
```

### Contained building blocks

| Building block | Responsibility | Notes |
|---|---|---|
| **Reverse Proxy** (`reverse-proxy`) | Single entry point; path-prefix routing; CORS; edge rate limiting. | `PathRemovePrefix` transform; `/.well-known/oauth-protected-resource` and `/.well-known/oauth-protected-resource/accounts/mcp` passthrough; destinations via Aspire service discovery. |
| **ConfigVault** (`configvault-service`) | Encrypted secret & certificate store; startup configuration bootstrap (`AddConfigVaultAsync`). | Starts first; serves `GET /v1/vault/bootstrap`; publishes `VaultAuditEvent` to `andor-audit`; alerts expiring certs/tokens via `request-notification`. |
| **Identity** (`user-identity`) | OpenIddict OAuth 2.0 / OIDC server, RFC 7591 MCP dynamic client registration, external providers, admin groups, audit trail. | Consumes `request-identity-user`; sends password reset e-mails to `request-notification`. |
| **Users** (`user-service`) | User profiles, preferred currency/language, avatars/thumbnails, and signup provisioning orchestrator. | Consumes `request-user-provisioning`; orchestrates Identity & Accounts creation; publishes `andor-users-events`. |
| **Budget / Accounts** (`accounts-api`) | Shared current accounts, financial movements, categories, payment methods, invites, recurring/planned jobs, CashFlow projection, Lemi AI assistant, and MCP server. | Consumes `request-account-creation`, `andor-accounts-events`, `andor-subscriptions-events`, `andor-users-events`; exposes `/ws` WebSocket and MCP endpoints. |
| **Assets & Brokers** (`assets-service`) | Personal assets (`Investment`, `RealEstate`, `Vehicle`, `Business`, `Person`, `Pet`, `Other`), valuations, covers, notes, AI-extracted attachments, brokers & holdings. | Calls `accounts-api` synchronously; consumes `andor-accounts-events`. |
| **Goals & Projects** (`goals-service`) | Financial goals (`Save`, `PayOffDebt`, `Project`), funding asset links, pace status, covers, and notes. | Calls `accounts-api` and `assets-service` synchronously; consumes `andor-accounts-events`. |
| **Tasks & Planning** (`tasks-service`) | Financial tasks, recurring obligations, movement matching/payment, plan summaries, reserves, 12-month calendar, and templates. | Calls `accounts-api` synchronously to create/settle movements; consumes `andor-accounts-events`. |
| **Chat** (`chat-api`) | Account-scoped real-time messaging via REST + SignalR hub, linked to Budget movements. | Calls `accounts-api` synchronously for membership/movements; consumes `andor-accounts-events`. |
| **Subscriptions** (`subscriptions-api`) | Subscription plans, billing state, and typed feature/limit entitlements (ADR-0010). | Publishes entitlement updates consumed by `accounts-api` (`EntitlementsSyncConsumer`). |
| **Onboarding** (`onboarding-api`) | Public signup (`start`, `verify`, `from-invite`). Only anonymous signup surface. | Calls `user-service`, `user-identity`, `communications-api`, and `accounts-api` (invite preview); reacts to `andor-users-events` for welcome e-mail. |
| **Communications** (`communications-api` + `andor-communications-external`) | Notification rules, templates, consent gating, and SMTP delivery via Azure Function. | Consumes `request-notification` and `andor-users-events` (`RecipientSyncConsumer`); dispatches to `send-communication` queue consumed by the Function. |
| **Foundation / Shared** | Base types, Result pattern, EF/Outbox/Service Bus helpers, `BaseController`, JWT, Swagger, `AuthorizationDomain`, `ConfigVault.Client`. | Shared libraries across slices; no slice-specific business logic. |

Per-domain references: [Domains index](../domains/index.md) · [Budget](../domains/budget.md) ·
[Personal Assets](../domains/personal-assets.md) · [Investing](../domains/investing.md) ·
[Goals](../domains/goals.md) · [Tasks](../domains/tasks.md) · [Chat](../domains/chat.md) ·
[Assistant (Lemi)](../domains/assistant.md) · [MCP](../domains/mcp.md) ·
[Subscriptions](../domains/subscriptions.md) · [Onboarding](../domains/onboarding.md) ·
[Communications](../domains/communications.md) · [Users](../domains/users.md) ·
[Identity](../domains/identity.md) · [ConfigVault](../domains/configvault.md) ·
[Reverse Proxy](../domains/reverse-proxy.md).

## 5.2 Level 2 — inside a vertical slice

Every slice is the **same seven projects**. This uniformity is deliberate: it makes any module
navigable once you have learned one, and lets CI treat modules interchangeably.

```mermaid
flowchart TB
    subgraph Slice["&lt;Module&gt; slice"]
      direction TB
      SVC["<b>*.Service</b> (or *.WebApi)<br/>Program.cs — entry point.<br/>Aspire defaults, Swagger, JWT,<br/>UseAkkaModules(), Use&lt;Module&gt;(), consumers"]
      BND["<b>*.Binder</b> — composition root<br/>*Ioc.cs (DI), *AkkaModule.cs (actors),<br/>Use&lt;Module&gt;Extensions.cs"]
      API["<b>*.RestApi</b><br/>Controllers : BaseController<br/>ApiExtensions.UseApi()"]
      APP["<b>*.Application</b><br/>Akka actors (Manager/Actor),<br/>*CommandsService / *QueriesService"]
      CON["<b>*.Contracts</b><br/>*Input / *Output DTOs"]
      INF["<b>*.Infrastructure</b><br/>DbContext, repository impls,<br/>entity configs, migrations"]
      DOM["<b>*.Domain</b><br/>AggregateRoot, ValueObjects,<br/>DomainEvents, I*Repository, Validators<br/><i>no framework refs</i>"]
    end

    SVC --> BND
    BND --> API & APP & INF
    API --> APP
    API --> CON
    APP --> DOM
    APP --> CON
    INF --> DOM
    APP -.->|"I*Repository"| INF
```

| Project | Contains | Depends on |
|---|---|---|
| `*.Domain` | Aggregates, entities, value objects, domain events, `ICommands*Repository` interfaces, validators, `*DomainErrorCode`. | `Foundation.Domain` only. |
| `*.Application` | `*ManagerActor` / `*Actor`, command handlers, `*CommandsService` / `*QueriesService` + interfaces. | `*.Domain`, `*.Contracts`, `Foundation.Application`, `AuthorizationDomain`. |
| `*.Contracts` | `*Input` / `*Output` DTOs at the REST boundary; independent of `Domain` types. | `Foundation.Contracts`. |
| `*.Infrastructure` | `DbContext`, repository implementations, `IEntityTypeConfiguration`s, EF migrations, outbox context provider. | `*.Domain`, `Foundation.Infrastructure`. |
| `*.Binder` | `*Ioc.cs` (DI registration), `*AkkaModule.cs` (actor wiring), one `Use<Module>Extensions.cs`. | `*.Application`, `*.Infrastructure`, `*.RestApi`. |
| `*.RestApi` | ASP.NET controllers extending `BaseController`; `ApiExtensions.UseApi()` registers the assembly part. | `*.Application`, `*.Contracts`, `Foundation.Api`. |
| `*.Service` / `*.WebApi` | `Program.cs`: `AddServiceDefaults()`, Swagger, JWT, `UseAkkaModules("<System>")`, `builder.Use<Module>(...)`, hosted consumers, migrations on start. | `*.Binder`, `ServiceDefaults`, `Authentication.Jwt`. |

### Dependency rules

- Dependencies point **inward**: `Service → Binder → {RestApi, Application, Infrastructure} → Domain`.
- `Application` knows repository **interfaces**; `Infrastructure` provides the implementations, wired in `Binder`.
- No slice references another slice's `Domain`, `Application` or `Infrastructure`. Cross-slice communication is events (Service Bus) or a published `Contracts` type.

## 5.3 Level 3 — the actor write model inside `*.Application`

Command-side writes never touch a repository directly from a service. They go through a two-actor
pattern per aggregate type.

```mermaid
flowchart LR
    CS["*CommandsService<br/>(façade for controllers)"]
    MGR["*ManagerActor<br/>one per aggregate type"]
    A1["*Actor (id = A)"]
    A2["*Actor (id = B)"]
    REPO["ICommands*Repository<br/>(fresh DI scope per load)"]
    DBc[("DbContext + Outbox")]

    CS -->|"Ask(command : ICommands&lt;TId&gt;)"| MGR
    MGR -->|"child name = f(command.Id)"| A1
    MGR --> A2
    A1 -->|"load on first use"| REPO
    REPO --> DBc
    A1 -->|"result"| CS
```

**`*ManagerActor`** — receives any `ICommands<TId>`, derives a child actor name from the
aggregate id, forwards the command, creating the child on first use (`Context.Child` /
`Context.ActorOf`).

**`*Actor`** — owns one aggregate instance's lifecycle as a state machine (`Become` +
`IWithUnboundedStash`):

```mermaid
stateDiagram-v2
    [*] --> Loading: actor created
    Loading --> Loading: mutation command → stash
    Loading --> Ready: aggregate loaded from repository (fresh DI scope) + Unstash
    note right of Loading
      Creation commands (CreateXCommand)
      are handled here directly —
      nothing to load yet.
    end note
    Ready --> Ready: mutation command → apply, persist aggregate + OutboxMessage
```

New aggregate commands follow this **Manager → Actor → Stash** shape rather than calling the
repository from the application service. See [ADR-0002](adr/0002-actor-model-for-writes.md).

## 5.4 Foundation building blocks (reference)

| Block | Key types |
|---|---|
| `Foundation.Domain` | `Entity<TId>`, `AggregateRoot<TId>` (raises `DomainEvent` into `Events`), `ICommandRepository<TEntity,TId>`, `DomainResult`, `Notification`, value objects (`Name`, `Description`, `Month`, `Year`, `StringValueObject`), `Enumeration`. |
| `Foundation.Application` | `ApplicationResult<T>` (implicit convert from `T`, accumulates errors/warnings/infos), `ICommands<TId>`, `ITenantService` / `TenantService`, `SearchInput` / `SearchOutput`. |
| `Foundation.Contracts` | `ErrorModel`, `DefaultResponse<T>`, `PaginatedListOutput`. |
| `Foundation.Api` | `BaseController.Result<T>(ApplicationResult<T>)` → `200/204/400/404/500` with `DefaultResponse<T>` + `TraceId`. |
| `Foundation.Infrastructure` | `GlobalQueryExtensions`, `TenantDbContextExtensions`, `QueryHelper`; **Outbox** (`OutboxDispatcher`, `IOutboxContextProvider`, `OutboxMessage`); **Service Bus** (`ServiceBusIoc.WithAzureServiceBusMessaging`, `IMessageSenderInterface`). |
| `Foundation.ServerServices` | `GlobalExceptionHandlerMiddleware`, JSON provider. |
| `ServiceDefaults` | `AddServiceDefaults()` — OpenTelemetry, `/health` + `/alive`, service discovery, standard HTTP resilience. |
| `AuthorizationDomain` | `ICurrentUserService` / `CurrentUserService`, `IAuthorizationService`, `Permissions`, license types. |
