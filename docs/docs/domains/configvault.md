# ConfigVault Domain

## Description

**ConfigVault** (`Andor.ConfigVault.*`, folder `Src/Administrations/Configurations`, service
`configvault-service`) is Andor's centralized **encrypted secret and runtime configuration store**.
It replaces the earlier Configurations module so that **no secrets ever live in `appsettings*.json`**.

Every deployable service starts up by calling `await builder.Configuration.AddConfigVaultAsync()`
(from `Andor.ConfigVault.Client`) before building its DI container, fetching only the decrypted
secrets assigned to its own service token.

| Fact | Value |
|---|---|
| Deployable service | `configvault-service` (`Andor.ConfigVault.Service`) |
| Public route prefix (reverse proxy) | `/vault/*` → forwarded with `/vault` stripped (used by Admin portal) |
| Direct service-to-service URL | Supplied at startup via `ConfigVault:Url` + `ConfigVault:Token` (Aspire `WithVault`) |
| DB schema | `ConfigVault` (`Secrets`, `SecretVersions`, `Assignments`, `Credentials`, `State`, `OutboxMessages`) |
| Encryption | ASP.NET Core Data Protection key ring protected by an RSA (≥ 3072-bit) certificate (`ConfigVault:Encryption:*`); each ciphertext is bound to its secret id and version id |
| Audit topic published | `andor-audit` (`VaultAuditEvent`, via transactional Outbox — never contains secret values or tokens) |
| Expiry alerts | `VaultExpiryAlertWorker` + `VaultExpiryNotifier` sends direct `request-notification` queue message (ADR-0012) |

## Domain model

| Entity | Responsibility |
|---|---|
| **`Secret`** | Catalog-defined secret metadata (`Name`, `Kind` — string or `certificate`, optional `CertificateUsage`: `signing` / `encryption`, expiry timestamp for PKCS#12 certificates). Defined in `ConfigVault:Catalog`, not invented ad-hoc in the UI. |
| **`SecretVersion`** | Immutable encrypted value (`Ciphertext`) bound to `(SecretId, VersionId)`. Rotating a secret appends a new version. |
| **`Assignment`** | Maps a `Secret` to a target `Service` under a specific `.NET IConfiguration` key (e.g. `ConnectionStrings:accounts`). |
| **`Credential`** | Service reader token (`cv1.<id>.<random>`) stored only as a cryptographic hash, with expiration and revocation state. |
| **`VaultAuditEvent`** | Written to `OutboxMessages` in the same DB transaction on every secret rotation, access change, token issuance/revocation, bootstrap read, or access denial. |

## Endpoints

### Service bootstrap (`VaultController`, `v1/vault`)

Authenticated with the service's reader token (`Authorization: Bearer cv1.<id>.<random>`, policy
`VaultPermissions.ReaderPolicy`).

| Method | Route | Description |
|---|---|---|
| `GET` | `/v1/vault/bootstrap` | Decrypts and returns only the secrets assigned to the calling service's credential, keyed by their target `IConfiguration` path. |

### Portal management (`VaultManagementController`, `v1/vault/management`)

Authenticated with an Identity JWT carrying scope `configvault.admin` and granular group permissions
(`configvault:read`, `configvault:manage`, `configvault:secrets:rotate`, `configvault:tokens:revoke`).

| Method | Route | Required permission | Description |
|---|---|---|---|
| `GET` | `/v1/vault/management` | `configvault:read` | Returns catalog metadata, assignments, certificate expiry dates, and token status (never plaintext values). |
| `PUT` | `/v1/vault/management/secrets/{name}/value` | `configvault:secrets:rotate` | Stores a new encrypted version of a secret. Takes effect immediately on next service restart. |
| `PUT` | `/v1/vault/management/secrets/{name}/access` | `configvault:manage` | Updates which services receive a secret and under which configuration key. |
| `POST` | `/v1/vault/management/services/{service}/tokens` | `configvault:manage` | Issues a new reader token for a service (raw token is returned once). |
| `POST` | `/v1/vault/management/tokens/{id}/revoke` | `configvault:tokens:revoke` | Immediately revokes a service reader token. |

## Startup & operations flow

```mermaid
sequenceDiagram
    autonumber
    participant Host as Aspire AppHost / Hosting Env
    participant Svc as Any Andor Service<br/>(e.g. accounts-api)
    participant CV as configvault-service
    participant DB as ConfigVault DB + Outbox
    participant SB as Azure Service Bus
    participant COM as communications-api

    Host->>Svc: start with ConfigVault__Url & ConfigVault__Token
    Svc->>CV: GET /v1/vault/bootstrap (Bearer cv1.<id>.<random>)
    CV->>DB: verify token hash, load assigned SecretVersions + write VaultAuditEvent
    CV->>CV: decrypt values with Data Protection key ring
    CV-->>Svc: { key: value, ... } → injected into IConfiguration
    Svc->>Svc: complete startup (EF Core, Service Bus, JWT)

    par background workers in ConfigVault
        DB->>SB: OutboxDispatcher → topic andor-audit (VaultAuditEvent)
    and
        CV->>CV: VaultExpiryAlertWorker checks expiring certs/tokens
        CV->>SB: VaultExpiryNotifier → queue request-notification
        SB->>COM: send expiry alert e-mail to operators
    end
```

## What stays outside ConfigVault

Only the bootstrap material itself lives outside the vault (in hosting environment variables or
protected host storage):

- ConfigVault's own database connection string (`ConnectionStrings:configvault`),
- ConfigVault's RSA encryption certificate and Data Protection key ring paths (`ConfigVault:Encryption:*`),
- ConfigVault's Service Bus settings, and
- Each consuming service's reader token (`ConfigVault:Token`).
