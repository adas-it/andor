# ConfigVault

Replaces the former Configurations module. ConfigVault stores secrets **encrypted** in its database, and every
service loads its own secrets into `IConfiguration` at startup.

## How it works

| Piece | What it does |
|---|---|
| Encryption | ASP.NET Data Protection. The key ring is protected by an RSA (≥ 3072 bits) certificate (`ConfigVault:Encryption:*`). Each ciphertext is bound to its secret id and version id. |
| Database | Schema `ConfigVault` (`ConnectionStrings:configvault`): `Secrets`, `SecretVersions` (ciphertext only), `Assignments`, `Credentials` (token hash only), `State`, `OutboxMessages`. |
| Access | Each service has its own reader token `cv1.<id>.<random>` and receives **only** the secrets assigned to it, under the configuration key of the assignment. |
| Administration | Admin portal → *System configuration → Vault*. Identity token with scope `configvault.admin` + group permission (`ConfigVault:Permissions`): `configvault:read`, `:manage`, `:secrets:rotate`, `:tokens:revoke`. Changes apply immediately (no Draft/Activation step). |
| Audit | Every change, issuance, revocation, bootstrap read and denial is a `VaultAuditEvent` written to the Outbox in the same transaction and published by the `OutboxDispatcher` to the Azure Service Bus topic `ServiceBus:TopicName` (`andor-audit`). Never contains values or tokens. |
| Catalog | `ConfigVault:Catalog` in the service's `appsettings.json`: installed services and secret definitions (name, kind, default assignments). Secrets are added there, not in the portal. |

Services call, right after `WebApplication.CreateBuilder`:

```csharp
await builder.Configuration.AddConfigVaultAsync(); // Andor.ConfigVault.Client
```

with the bootstrap settings `ConfigVault:Url` and `ConfigVault:Token` (Aspire supplies both). Without either
setting the call does nothing (standalone run with User Secrets); with only one, startup fails.

What stays **outside** the vault: its own connection string, certificate/key ring paths, its Service Bus settings,
and each service's reader token.

## Certificates

A secret of kind `certificate` holds a PKCS#12 file (base64, no password) and records when it expires; the portal shows
the date. When the catalog gives it a `CertificateUsage` (`signing` or `encryption`), the vault generates a self-signed
certificate valid for two years while it has no value.

Identity signs and encrypts its tokens with `identity-signing-certificate` and `identity-encryption-certificate`. After
the vault creates them, restart Identity once. Replacing either one signs everybody out.

## Local setup (once)

```powershell
# 1. Encryption certificate + key ring (ignored by Git)
.\build\New-ConfigVaultEncryptionCertificate.ps1 -OutputDirectory '.\Src\Administrations\Configurations\.local' -DevelopmentUnrestricted

# 2. Andor.ConfigVault.Service\appsettings.Development.json (ignored by Git):
#    ConnectionStrings:configvault, ServiceBus (TopicName andor-audit), ConfigVault:Encryption paths (..\.local\...),
#    ConfigVault:ProvisioningFile = ..\.local\provision.json  (JSON object: secret name -> value, one per catalog secret)

# 3. Create the schema (the service also applies pending migrations on every start), then provision
#    (prints one token per service, once)
dotnet run --project Src\Administrations\Configurations\Andor.ConfigVault.Service -- --vault-migrate
dotnet run --project Src\Administrations\Configurations\Andor.ConfigVault.Service -- --vault-provision

# 4. Give each token to Aspire
dotnet user-secrets set "Parameters:configvault-<service>-token" "<token>" --project Src\Administrations\Aspire\Andor.AppHost
```

Then delete or protect `provision.json`. Back up the certificate, private key, key ring **and** the database together:
losing the key material makes stored values unrecoverable. Never regenerate the certificate for an existing vault.

## Operations

- **Rotate a value**: portal → Vault → Secrets → secret → *New value*. Restart the services that receive it (both
  ends of a shared client secret, e.g. Identity + Admin portal for `admin-web-client`).
- **New token**: portal → Vault → Services → service → *Issue token* (shown once). Update the Aspire parameter /
  host setting, restart the service, then revoke the old token.
- **New secret**: add it to `ConfigVault:Catalog`, restart the vault, set its value in the portal.
- **Without the portal** (operator on the vault host, audited as `local-installer`, values never printed):
  ```powershell
  # set a value from standard input, or copy another secret's value (e.g. a shared database)
  Get-Content value.txt | dotnet run --project Src\Administrations\Configurations\Andor.ConfigVault.Service -- --vault-set-secret <name>
  dotnet run --project Src\Administrations\Configurations\Andor.ConfigVault.Service -- --vault-copy-secret <source> <target>
  # issue a reader token (default 90 days); only the token is written to standard output, so pipe it straight into Aspire
  $env:Logging__LogLevel__Default = "None"
  $token = dotnet run --project Src\Administrations\Configurations\Andor.ConfigVault.Service -- --vault-issue-token <service> 90
  dotnet user-secrets set "Parameters:configvault-<service>-token" ($token | Select-Object -Last 1) --project Src\Administrations\Aspire\Andor.AppHost
  ```
- Production: provide real certificate paths (`ConfigVault:Encryption:*`) and `ConnectionStrings:configvault`
  through the host's protected configuration; never run `-DevelopmentUnrestricted` keys in production.
