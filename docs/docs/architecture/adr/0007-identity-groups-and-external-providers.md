# ADR-0007: Identity groups, `groups` claim and Microsoft (Entra) sign-in for administrators

- **Status:** Accepted
- **Date:** 2026-11-17
- **Deciders:** Lucas Oliveira
- **Relates to:** arc42 §8, `Src/Administrations/Identity`

## Context

The Identity service (ASP.NET Core + OpenIddict) knew a single authorization group per account (`ApplicationUser.Group`,
free text, configured administrator names such as `Administrador`). Administrators could only use a local account, and
external OpenID Connect providers could not map to an administrator group on purpose. We now need:

- the groups `Admin` and `Users` (default), created at startup, with every account in `Users`;
- queries and administrator-only operations to change membership, without self-elevation;
- the groups in the OpenIddict tokens and backend authorization based on them;
- Microsoft (Entra ID) sign-in for **administrative** users, with Entra groups mapped to Andor groups (end-user
  federation comes later).

Plans (Free/Pro/Premium), entitlements and Stripe are planned but are **not** part of this decision.

## Decision

We will model groups in the identity context with native EF Core / ASP.NET Core / OpenIddict features and no new package.

- **Groups ≠ plans.** A group answers "what may this account do in the platform" (authorization). A plan will answer
  "what has this customer bought" and will be its own concept that can *read* or *grant* groups later; nothing here
  couples the two, and nothing blocks it.
- **Tables.** `Groups` (`Admin`, `Users`, plus any configured or migrated group) and `UserGroups` (account, group,
  `Source`). An account can have several groups. `ApplicationUser.Group` stays as the *primary* group for screens that
  show one group and is always one of the memberships.
- **Seed.** `UserGroupService.SeedAsync` runs at startup, after migrations and before the bootstrap administrator. It is
  idempotent: it creates missing groups, adds `Users` to every account and migrates the former single group
  (legacy `User` becomes `Users`; members of the former administrator groups `Administrador` and
  `Administrador Senior` are moved to `Admin`, external mappings to them now point at `Admin`, and the former groups are
  deleted: `Admin` is the only administrator group, in Identity, the Admin Portal, ConfigVault, Communications,
  Subscriptions and Accounts). Concurrent starts at worst leave work for
  the next start.
- **Automatic membership.** Local creation (admin API, bootstrap, `api/auth/register`, provisioning consumer) and first
  external sign-in add `Users`.
- **Who may change membership.** `PUT/DELETE v1/users/{id}/groups/{group}` require the administration policy *and*
  `UserGroupService` re-checks in the database that the caller is an enabled, unlocked administrator now (not from
  the token, which can be up to 15 minutes old). Nobody changes their own groups, `Users` cannot be removed, unknown groups
  are rejected, and the last active administrator cannot be removed from administration. Creating an account directly
  in an administrator group and creating/changing/deleting a mapping that points to one use the same DB check.
  Ordinary users have no endpoint that changes groups at all.
- **Claim.** Tokens carry one `groups` claim value per group (access and identity tokens) next to the role claims.
  Groups are read from the database at authorization, at password-grant issuance and at authorization-code/refresh
  redemption — never copied from the session cookie. OpenIddict serializes a single value as a string and several as
  an array, so clients must accept both. **Staleness:** a token keeps its groups until it expires (15 min) or is
  renewed; membership changes also rotate the security stamp, which ends browser sessions. The administration policy
  accepts `groups` or role claims, so tokens issued before this change keep working.
- **Backend authorization.** The `UsersAdministration` policy (scope `users.admin` + administrator group) is based on
  the `groups`/role claims; resource APIs should use the same claim.
- **Microsoft / Entra.** An administrator enables the provider and maps Entra group object IDs to Andor groups. Mapping to
  `Admin` is allowed. At each external sign-in **all** matching mappings apply, the lowest priority sets the primary group,
  and only memberships whose `Source` is that provider (`external:{key}`) are synchronized, so assignments made by an
  administrator survive. The account is created locally on first sign-in and is identified only by
  hash(provider, issuer, subject) — never by e-mail — so a matching e-mail cannot take over a local account.
  Mapping changes and provider disable revoke the provider's sessions. Configuration must use a tenant-specific
  authority (`https://login.microsoftonline.com/{tenant-id}/v2.0`); `common`, `organizations` and `consumers` are
  rejected at startup.
- **Issuer fix.** The OpenID Connect handler removes `iss` from the principal, so the validated issuer is captured in
  `OnTokenValidated` and passed on in the authentication properties; without it every external sign-in was denied.

## Options considered

| Option | Pros | Cons |
|---|---|---|
| **A — group tables + memberships (chosen)** | Several groups, auditable source, fits EF/OpenIddict | One migration, seed to maintain |
| B — keep the single `Group` string | No migration | No second group, no `Admin`+`Users`, no per-source sync |
| C — ASP.NET Core Identity roles tables | Standard shape | Brings a second user model next to `ApplicationUser`; large change |

## Consequences

### Positive

- Administrators can sign in with Microsoft; Entra group changes take effect at the next sign-in.
- Escalation paths are closed in the service, not only in controllers.

### Negative / accepted trade-offs

- Group changes reach tokens only on renewal (≤ 15 min). Use short access tokens; removal also ends browser sessions.
- External administrators rely on the IdP for MFA (Conditional Access); local administrators still use TOTP.
- A membership removed by an administrator that comes from a provider mapping is granted again at the next sign-in
  unless the mapping or the Entra group changes.
- Entra "groups overage" (> 200 groups) yields no `groups` claim and therefore no mapping: the sign-in is denied.
  Prefer app roles (`GroupClaim` = `roles`) or filter groups to the application in the Entra app registration.
- Keep a local break-glass administrator (the bootstrap `Admin` account) outside Entra.

### Follow-up

- Remove `Users.Group` once every screen shows several groups (new migration).
- Plans/entitlements/Stripe: a separate ADR; they may grant or read groups but are not groups.
- Entra setup: app registration with redirect `https://<identity-host>/signin-external/<key>`, ID tokens, optional claim
  `groups` (group IDs); configure `ExternalProviders:<key>` (`Name`, `Authority`, `ClientId`, `ClientSecret`, `GroupClaim`)
  via user secrets or ConfigVault, then enable the provider and add mappings in Admin.Web.
