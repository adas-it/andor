# ADR-0008: Identity audit trail

- **Status:** Accepted
- **Date:** 2026-11-18
- **Deciders:** Lucas Oliveira
- **Relates to:** ADR-0007, arc42 §8, `Src/Administrations/Identity`

## Context

The Admin Portal had an "Audit" entry in its navigation but nothing behind it. With groups and external providers
(ADR-0007) administrators can now change who may do what, so those changes, and failed or denied attempts such as
an account trying to add itself to `Admin`, must be reviewable afterwards.

## Decision

We add an append-only audit trail to the identity context, with EF Core and no new package.

- **Storage.** Table `AuditEntries` (`OccurredAt` UTC, `Category`, `Action`, `Outcome`, actor, target, short
  `Details`), indexed by time and by category. Names are copied into the row so entries stay readable after an
  account is renamed or deleted. The only write path is `AuditTrail.RecordAsync`; no endpoint updates or deletes.
- **What is recorded.** Sign-in success and failure of known accounts and lockouts; user creation, password reset,
  disable/enable, unlock and MFA reset; group membership changes; external provider enable/disable and group
  mapping changes; external sign-in success or denial.
- **Outcomes.** `success`, `failure`, and `denied` for requests refused for lack of permission, which is how an
  attempted privilege elevation shows up.
- **Best effort.** A failure to write an entry is logged and never breaks the audited operation. `AuditTrail` is an
  optional constructor argument of the services, so existing callers and tests keep working.
- **No secrets.** Passwords, tokens, one-time codes and external subject/email/group lists are never stored; `Details`
  is truncated to 512 characters.
- **Read API.** `GET v1/audit` (filters: category, outcome, period, text; paged, newest first) behind the existing
  `UsersAdministration` policy. The Admin Portal forwards it through its BFF and shows it on the Audit page.

## Consequences

- Operations are audited after they run. Because audit and operation do not share a transaction, a crash between the
  two can lose an entry; this is accepted for now.
- Sign-in failures for **unknown** user names are not stored, so anonymous requests cannot grow the table.
- There is no retention or purge job yet; the table grows with use and needs one before production volumes.
- Audit data is separate from groups, plans and entitlements, so the future Free/Pro/Premium and Stripe work can add
  its own categories without changing this design.
