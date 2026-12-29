# Identity & Access Domain

## Description

The **Identity** service (`Andor.Identity.*`, folder `Src/Administrations/Identity`, service
`user-identity`) is Andor's **OAuth 2.0 / OpenID Connect Authorization Server**, credential store,
and administration identity provider, built on **ASP.NET Core Identity** and **OpenIddict**.

| Fact | Value |
|---|---|
| Deployable service | `user-identity` (`Andor.Identity.Service`) |
| Public route prefix (reverse proxy) | `/identity/*` → forwarded with `/identity` stripped |
| Signing & encryption keys | `identity-signing-certificate` and `identity-encryption-certificate` loaded from [ConfigVault](configvault.md) at startup |
| DB schema | `Identity` (`IdentityDbContext`) |
| Integration queues consumed | `request-identity-user` (`IdentityProvisioningConsumer`), audit queue/topic (`IdentityAuditConsumer`) |
| Direct Service Bus send | Password reset e-mail request to `request-notification` via `PasswordResetSender` (ADR-0012) |
| Key ADRs | [ADR-0007](../architecture/adr/0007-identity-groups-and-external-providers.md), [ADR-0008](../architecture/adr/0008-identity-audit-trail.md), [ADR-0009](../architecture/adr/0009-external-providers-in-database.md), [ADR-0010](../architecture/adr/0010-plans-entitlements-and-account-permissions.md), [ADR-0012](../architecture/adr/0012-accepted-layering-and-actor-deviations.md) |

## Capabilities

- **OAuth 2.0 / OIDC token issuance** (`ConnectController`, `TokenController`):
  - Authorization Code + PKCE for SPAs (Kenobi web app, Thrawn admin portal) and MCP clients.
  - Client Credentials for service-to-service calls (e.g. `onboarding-api` calling `user-service`).
  - Refresh Token rotation and revocation.
  - Standard discovery documents (`/.well-known/openid-configuration`, JWKS).
- **MCP Dynamic Client Registration (RFC 7591)** (`McpClientsController`): allows external AI
  assistants such as Claude to register an OAuth client dynamically and obtain scoped access tokens
  for the [MCP endpoint](mcp.md).
- **External identity providers in database** (`ExternalSignInController`,
  `ExternalProvidersAdministrationController`): OIDC / OAuth social login providers (e.g. Google,
  Microsoft) are configured dynamically in the database rather than static `appsettings.json`
  (see [ADR-0009](../architecture/adr/0009-external-providers-in-database.md)).
- **Account lifecycle & security** (`AccountController`, `OwnAccountController`,
  `InitialPasswordController`): sign-in, sign-out, initial password setup via onboarding ticket,
  password change, password reset (dispatched via `PasswordResetSender` to `request-notification`).
- **Administrative groups & client applications** (`UsersAdministrationController`,
  `GroupsAdministrationController`, `ClientApplicationsController`): RBAC groups for operational
  portals (such as `configvault:*` permissions). Per [ADR-0010](../architecture/adr/0010-plans-entitlements-and-account-permissions.md),
  **Identity groups never grant access to a user's budget data** and **subscription plans are never
  embedded as JWT claims**.
- **Audit trail** (`AuditController`, `IdentityAuditConsumer`): immutable record of sign-ins,
  credential changes, admin actions, and token events ([ADR-0008](../architecture/adr/0008-identity-audit-trail.md)).

## Controllers & API surface

Per [ADR-0012](../architecture/adr/0012-accepted-layering-and-actor-deviations.md), Identity
controllers do not extend `BaseController` because OAuth 2.0 / OIDC / RFC 7591 require
specification-defined response and error shapes.

| Controller | Purpose |
|---|---|
| `ConnectController` | `/connect/authorize`, `/connect/token`, `/connect/userinfo`, `/connect/logout` (OpenIddict protocol endpoints). |
| `TokenController` | Token exchange and session helpers. |
| `McpClientsController` | RFC 7591 dynamic client registration for MCP connectors. |
| `AccountController` | Interactive login, logout, password reset initiation and confirmation. |
| `OwnAccountController` | Self-service password change, linked external logins, and active sessions. |
| `InitialPasswordController` | Completes initial password setup using the one-time ticket issued by Onboarding. |
| `ExternalSignInController` | Challenge and callback endpoints for external OIDC/OAuth providers. |
| `ExternalProvidersAdministrationController` | Admin CRUD for external identity providers stored in SQL Server. |
| `UsersAdministrationController` | Admin user lookup, lock/unlock, and group assignment. |
| `GroupsAdministrationController` | Admin management of operational RBAC groups and permissions. |
| `ClientApplicationsController` | Admin management of OpenIddict OAuth client applications. |
| `AuditController` | Query endpoint for identity audit events. |
| `TestSupportController` | Local-only E2E test helpers (`TestSupport__Enabled=true`; refused in Production). |

## How Identity communicates with other services

```mermaid
flowchart TB
    CV["configvault-service"] -->|"startup bootstrap:<br/>signing & encryption certs"| IDP["user-identity<br/>(OpenIddict + Identity DB)"]

    CLI["Web / Admin / MCP Client"] -->|"OIDC / PKCE / RFC 7591"| RP["reverse-proxy (/identity/*)"]
    RP --> IDP

    ONB["onboarding-api"] -->|"Client Credentials token<br/>+ initial password ticket"| IDP
    USV["user-service"] -->|"queue: request-identity-user"| IDP
    IDP -->|"queue: request-notification<br/>(password reset e-mail)"| COM["communications-api"]

    ALL["All API Services<br/>(accounts, assets, goals, tasks,<br/>users, chat, subscriptions, vault)"] -.->|"JWT signature validation<br/>(JWKS / Issuer / Audience)"| IDP
```

### Accepted deviations (ADR-0012)

1. `Andor.Identity.Application` works directly with EF Core / OpenIddict / ASP.NET Core Identity
   behind `IIdentityDbContext` instead of Akka actors.
2. `PasswordResetSender` sends password reset notification requests directly to Azure Service Bus
   (`request-notification`) using a queue-scoped credential.
3. Controllers return OAuth/OIDC/RFC 7591 payloads rather than `DefaultResponse<T>`.
