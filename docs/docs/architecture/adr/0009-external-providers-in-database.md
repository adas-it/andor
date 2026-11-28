# ADR-0009: External identity providers stored in the database

- **Status:** Accepted
- **Date:** 2026-11-18
- **Deciders:** Lucas Oliveira
- **Relates to:** ADR-0007, ADR-0008, `Src/Administrations/Identity`

## Context

External OpenID Connect providers were only read from the `ExternalProviders:<key>` configuration section, so the
Admin Portal screens were empty unless an operator edited configuration files and restarted the service. Providers
must be created, edited and deleted from the Admin Portal and persisted in the database. The configuration section
is no longer read at all; the database is the only source.

## Decision

- A new table `ExternalProviderDefinitions` stores key, name, authority, client id, **protected** client secret and
  the group claim name. The secret is protected with ASP.NET Core Data Protection (keys already persisted in the
  Identity database) and is never returned by the API; an update with a blank secret keeps the stored one.
- `ExternalProviderRegistry` (singleton) holds the providers of the database. It is refreshed at startup and
  after every change, and registers or removes the authentication scheme `External.{key}` at runtime
  (callback `/signin-external/{key}`). Existing `ExternalProviders:<key>` configuration entries are ignored and
  must be recreated in the portal.
- Management endpoints: `POST v1/external-providers`, `PUT v1/external-providers/{key}/settings`,
  `DELETE v1/external-providers/{key}`, behind the `UsersAdministration` policy. Every change is audited
  (`external-provider.created|updated|deleted`, ADR-0008) and revokes the caller's sessions like other sensitive
  changes. Deleting a provider that has a mapping to an administrator group re-checks the administrator
  membership in the database.
- Validation (`ExternalProviders.Problems`): key `[A-Za-z0-9-]` up to 64 characters, HTTPS authority without
  user info, query or fragment, no multi-tenant Microsoft authority, no literal link-local or unspecified IP
  (basic SSRF guard), length limits on the remaining fields.
- The Admin Portal page `Identity providers` gets add, edit and delete forms and shows the redirect URL to
  register at the provider.

## Consequences

- Deleting a provider removes its state and group mappings but keeps linked accounts and their memberships.
- The external account key is a hash of provider, issuer and subject, so changing the authority of a provider
  makes existing users appear as new external accounts.
- Other Identity instances pick up changes only after a restart (no cross-instance invalidation yet).
- The SSRF guard only covers literal IP addresses; host names resolving to internal addresses are not checked.
- This change was written without a compiler; the migration `20261118190000_ExternalProviderDefinitions` must be
  applied and the solution built and tested before release.

## Diagnostics (addendum)

The portal edits a provider in four steps (identification, connection, credentials, review). Two read-only
diagnostics help before and after saving:

- **Test connection** (`POST v1/external-providers/test-connection`): downloads the discovery document of the
  authority and checks that the issuer matches and that the endpoints are HTTPS. The request refuses link-local and
  unspecified addresses after DNS resolution, does not follow redirects and is limited to 10 s and 256 KB. It is audited
  as `external-provider.tested`.
- **Test mapping** (`POST v1/external-providers/{provider}/mappings/test`): runs the sign-in's mapping query for group
  values typed by the administrator and returns the rule trace, the main group and the groups that would be granted.
  Nothing is changed.

A test sign-in through a popup (as in the configuration client) is not implemented.
