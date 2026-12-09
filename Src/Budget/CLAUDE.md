# CLAUDE.md (Budget / Accounts)

## Domain events

In Accounts, a command saves the change and raises one domain event per thing changed; history, balance, chat and
notices are separate consumers, one job each (see `docs/docs/domains/budget.md`). A new account domain event must be
mapped in `AccountChanges` (unmapped ones save the whole aggregate), and a new topic subscription has to be created in
the Service Bus namespace (`<topic>` and `<topic>-dev`) before the deploy.

## Field encryption

Text columns with personal data (names, descriptions, file names, imported file names, JSON snapshots, card last 4) are stored encrypted (AES-GCM, `enc:v1:` prefix). A new such column needs all three: `FieldEncryption.Converter("Accounts.<Table>.<Column>")` in its entity config, `.HasMaxLength(FieldEncryption.EncryptedLength(<plain max>))`, and an entry in `Andor.Accounts.Infrastructure/EncryptedColumns.cs` so the backfill encrypts rows already stored. A column that is encrypted cannot be filtered, sorted or indexed by its value.
