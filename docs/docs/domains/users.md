# Users Domain

## Description

The **Users** bounded context (`Andor.Users.*`, folder `Src/Users`, service `user-service`) is the
**system of record for user profiles and preferences** and acts as the **provisioning orchestrator**
when a new person completes signup.

| Fact | Value |
|---|---|
| Deployable service | `user-service` (`Andor.Users.Service`) |
| Public route prefix (reverse proxy) | `/users/*` → forwarded with `/users` stripped |
| Controller base routes | `v1/Users`, `v1/Avatar`, `v1/PublicThumb` |
| DB schema | `Users` (`UsersDbContext`) |
| Integration topic published | `andor-users-events` |
| Integration queues produced | `request-identity-user`, `request-account-creation` |
| Integration queue consumed | `request-user-provisioning` |
| Accepted deviation (ADR-0012) | `User` writes go straight through the repository (no Akka actors); domain events still ride the transactional Outbox. |

## Domain model

### `User` — aggregate root (`UserId`)

| Field | Notes |
|---|---|
| `Id` (`UserId`) | `uniqueidentifier` shared across Identity, Budget, Chat, and Communications. |
| `Name` | Display name (`Name` value object). |
| `Email` | Primary e-mail address (private — only returned to the user themselves). |
| `Currency` | Preferred ISO currency (`Andor.Shared.Lookups.Currency`). |
| `Language` | Preferred UI/notification language (`Andor.Shared.Lookups.Language`). |
| `Avatar` | Optional profile image and generated thumbnail (served as binary streams, not wrapped in `DefaultResponse<T>` per ADR-0012). |

## Endpoints

All endpoints except public thumbnail retrieval require a valid Bearer JWT (`[Authorize]`).

| Method | Route | Description |
|---|---|---|
| `GET` | `/v1/Users/{id}` | Returns the signed-in user's own profile and preferences (`UserPreferencesOutput`). Returns `204 NoContent` if `id != currentUser.UserId` to avoid leaking personal e-mail data. |
| `PUT` | `/v1/Users` | Updates the signed-in user's profile (name, preferred currency, preferred language). |
| `GET` | `/v1/Users/{id}/public-data` | Returns non-sensitive public profile data (`UserPublicData`: display name, avatar reference) used by shared accounts and chat. |
| `GET` | `/v1/Users/currency` | Lists supported currencies from `Andor.Shared.Lookups.Currency`. |
| `GET` | `/v1/Users/language` | Lists supported languages from `Andor.Shared.Lookups.Language`. |
| `GET` / `PUT` / `DELETE` | `/v1/Avatar` | Uploads, retrieves, or removes the current user's avatar image. |
| `GET` | `/v1/PublicThumb/{id}` | Serves a user's public avatar thumbnail (binary response). |

## Provisioning & communication flow

`user-service` is the central coordinator whenever a user is created or updates their profile:

```mermaid
flowchart LR
    ONB["onboarding-api"] -->|"POST /v1/users (sync HTTP)<br/>or queue: request-user-provisioning"| USV["user-service<br/>(Users DB + Outbox)"]

    USV -->|"queue: request-identity-user"| IDP["user-identity<br/>(IdentityProvisioningConsumer)"]
    USV -->|"queue: request-account-creation"| ACC["accounts-api<br/>(AccountProvisioningConsumer)"]

    USV -->|"topic: andor-users-events<br/>UserCreatedDomainEvent / UserUpdated"| SB[("Azure Service Bus")]

    SB -->|"RecipientSyncConsumer"| COM["communications-api"]
    SB -->|"UserCreatedConsumer"| ONB
    SB -->|"MemberProfileSyncConsumer"| ACC

    ACC -.->|"GET /v1/Users/{id}/public-data<br/>(fallback lookup)"| USV
```

### How slices interact with Users

- **Onboarding → Users**: During signup verification, `onboarding-api` calls `user-service`
  (and also supports the `request-user-provisioning` queue via `UserProvisioningRequestedConsumer`)
  to create the canonical `User` record.
- **Users → Identity & Accounts**: Upon creating a `User`, `user-service` sends dedicated
  command messages to `request-identity-user` (so `user-identity` creates login credentials) and
  `request-account-creation` (so `accounts-api` provisions the user's initial personal budget account).
- **Users → Everyone (`andor-users-events`)**: `UserCreatedDomainEvent` and profile update events
  are persisted in the Outbox and published to `andor-users-events`:
  - `communications-api` (`RecipientSyncConsumer`) maintains its local `Recipient` projection
    (e-mail, name, language) for outbound notifications.
  - `accounts-api` (`MemberProfileSyncConsumer`) keeps member display names in sync; for members
    created before topic sync, `accounts-api` also queries `user-service` synchronously via
    `UsersDirectory`.
  - `onboarding-api` (`UserCreatedConsumer`) triggers the welcome e-mail once the `User` actually
    exists.
