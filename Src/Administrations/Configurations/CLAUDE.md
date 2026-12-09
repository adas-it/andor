# CLAUDE.md (ConfigVault)

## Secrets: ConfigVault

Secrets never live in `appsettings*.json`. `Src/Administrations/Configurations` is the ConfigVault module (see its README): services call `await builder.Configuration.AddConfigVaultAsync()` right after `CreateBuilder`, and the AppHost passes `ConfigVault:Url` + `ConfigVault:Token` via `WithVault(...)`. A new secret is declared in `ConfigVault:Catalog` and set through the Admin portal.
