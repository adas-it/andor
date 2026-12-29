# Domains & Components

This section is the **working reference for every bounded context and infrastructure service** in
Andor. Where the [Architecture (arc42)](../architecture/index.md) section takes the system-level
view, these pages stay inside one slice: its **domain model**, REST **contracts**, **endpoint
tables**, business rules, **`DomainErrorCode` catalogue**, and how it communicates with neighboring
services.

Every business capability is built as the same seven-project **vertical slice**
(`*.Domain`, `*.Application`, `*.Contracts`, `*.Infrastructure`, `*.Binder`, `*.RestApi`,
`*.Service`) — see [chapter 5, Building Block View](../architecture/05-building-block-view.md) for
the shape and [ADR-0011](../architecture/adr/0011-microservices-monorepo.md) for why.

## Domain & service reference

### Business domains

| Domain | Covers | Service / Hosting |
|---|---|---|
| [Budget](budget.md) | Shared current accounts, financial movements, categories / sub-categories / payment methods, member invites, recurring & planned movements, and monthly CashFlow projection. | `accounts-api` (`Andor.Accounts.Service`) |
| [Personal Assets](personal-assets.md) | Physical possessions, investments, liabilities, valuations, notes, custom covers, and AI-extracted document attachments. | `assets-service` (`Andor.Assets.Service`) |
| [Investing & Brokers](investing.md) | Investment brokers, balances, cash transfers linked to Budget, allocation parts, and holdings. | `assets-service` (`Andor.Assets.Service`) |
| [Goals & Projects](goals.md) | Financial goals (`Save`, `PayOffDebt`, `Project`), funding asset links, pace tracking, custom covers, and notes. | `goals-service` (`Andor.Goals.Service`) |
| [Tasks & Planning](tasks.md) | Financial tasks, recurring obligations, movement matching/payment, plan summaries, reserves, 12-month calendar, and templates. | `tasks-service` (`Andor.Tasks.Service`) |
| [Chat](chat.md) | Account-scoped real-time messaging (REST + SignalR hub) with movement references and member sync. | `chat-api` (`Andor.Chat.Service`) |
| [Assistant (Larito)](assistant.md) | Conversational financial AI assistant with streaming sessions and AI-generated drafts. | Hosted in `accounts-api` |
| [Claude connector (MCP)](mcp.md) | Model Context Protocol endpoint allowing external AI clients to query/act on accounts via OAuth 2.0. | Hosted in `accounts-api` (`/.well-known` + `/mcp`) |
| [Subscriptions](subscriptions.md) | Plans, subscriptions, and typed feature/limit entitlements enforced across Budget and Planning slices. | `subscriptions-api` (`Andor.Subscriptions.Service`) |
| [Onboarding](onboarding.md) | Public signup flow (`start` → verification code → `verify` / `from-invite`), the only anonymous signup surface. | `onboarding-api` (`Andor.Onboarding.Service`) |
| [Communications](communications.md) | Rules, templates, consent-gated outbound notifications, and SMTP delivery via Azure Function. | `communications-api` + `andor-communications-external` |

### Platform & administration services

| Component | Covers | Service / Hosting |
|---|---|---|
| [Users](users.md) | User profile & preferences (currency, language), avatars/thumbnails, and signup provisioning orchestration. | `user-service` (`Andor.Users.Service`) |
| [Identity & Access](identity.md) | OpenIddict OAuth 2.0 / OIDC server, RFC 7591 MCP dynamic clients, external providers, admin groups, and audit trail. | `user-identity` (`Andor.Identity.Service`) |
| [ConfigVault](configvault.md) | Encrypted secret store, Data Protection key ring, startup bootstrap (`AddConfigVaultAsync`), certificate expiry alerts, and audit. | `configvault-service` (`Andor.ConfigVault.Service`) |
| [Reverse Proxy (YARP)](reverse-proxy.md) | Single HTTPS ingress, prefix stripping, CORS, edge rate limiting, and service discovery routing. | `reverse-proxy` (`Andor.Admin.ReverseProxy.Yarp`) |

## How all domains talk to each other

```mermaid
flowchart TB
    RP["Reverse Proxy (YARP)<br/>Single HTTPS Ingress"]
    CV["ConfigVault<br/>Startup Secrets Bootstrap"]
    IDP["Identity (OpenIddict)<br/>JWT / OIDC / MCP OAuth"]
    SB[("Azure Service Bus<br/>Topics & Queues")]

    subgraph Core["Core & Planning"]
      ACC["Budget (accounts-api)<br/>+ Larito AI + MCP"]
      AST["Assets & Brokers<br/>(assets-service)"]
      GOL["Goals & Projects<br/>(goals-service)"]
      TSK["Tasks & Planning<br/>(tasks-service)"]
      CHT["Chat (chat-api)<br/>REST + SignalR"]
    end

    subgraph Platform["Users, Growth & Billing"]
      ONB["Onboarding<br/>(onboarding-api)"]
      USV["Users<br/>(user-service)"]
      SUB["Subscriptions<br/>(subscriptions-api)"]
      COM["Communications<br/>(communications-api + Function)"]
    end

    RP --> Core & Platform & IDP & CV
    CV -.->|"GET /v1/vault/bootstrap (all services)"| Core & Platform & IDP

    GOL -->|"HTTP"| AST
    GOL & AST & TSK & CHT -->|"HTTP (authz, movements)"| ACC
    ACC -->|"HTTP (UsersDirectory)"| USV
    ONB -->|"HTTP (signup, invite, notify)"| USV & IDP & COM & ACC

    ACC & USV & SUB & ONB & COM & IDP & CV <-->|"Async events & queues"| SB
    AST & GOL & TSK & CHT <--|"andor-accounts-events"| SB
```

Cross-slice synchronous and asynchronous flows are traced step by step in
[chapter 6, Runtime View](../architecture/06-runtime-view.md).
