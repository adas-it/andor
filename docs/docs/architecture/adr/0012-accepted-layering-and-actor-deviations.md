# ADR-0012: Accepted deviations from the layering and actor rules

- **Status:** Accepted
- **Date:** 2026-12
- **Deciders:** Architect (sole maintainer)
- **Relates to:** [ADR-0002](0002-actor-model-for-writes.md), [ADR-0003](0003-transactional-outbox.md), [ADR-0006](0006-consumer-owned-integration-event-types.md)

## Context

A code review (December 2026) found places where the code does not follow the layout in
[§5](../05-building-block-view.md) or the write path of ADR-0002. Each was checked for a real risk
(lost messages, data leaking across users or tenants, broken concurrency). Where there was one, the code was
fixed. The deviations below (1, 2, 4, 5, 6 and 7) carry no such risk and are kept on purpose.

## Decision

1. **`Andor.Identity.Application` uses EF Core, OpenIddict and ASP.NET Core authentication directly.**
   The module's use cases are written over change-tracked entities (`ApplicationUser`, `IdentityGroup`,
   `ExternalProviderDefinition`…) behind the `IIdentityDbContext` port, and the external providers register
   their OpenID Connect schemes at runtime. Replacing this with repository ports would rewrite about 90 queries
   with no behaviour gain. What was moved out: the controllers no longer touch the context (the group mappings
   went to `ExternalGroupMappingService` and the `IExternalGroupMappingRepository` port), and the
   `Andor.Identity.RestApi` project no longer references EF Core. The tests use the in-memory provider through
   the same port, so the port is already the seam.
   *Risk check:* none at runtime or for security; the cost is that a change of ORM would touch the Application project.

2. **`User` and `Notification` writes do not go through Akka actors.**
   `UserCommandsService` and `NotificationRequestService` persist through their repository directly. Both
   aggregates are written by one message at a time per user or per request (the queue consumers and the
   idempotency key serialise them), and `Notification` is append-only. The outbox is **not** bypassed: the
   events are raised by the aggregate and saved with it (see 3).
   *Risk check:* a concurrent double write of the same `User` is the only exposure; creation is idempotent
   (an existing user is re-provisioned, not duplicated) and the profile update is last-write-wins.

3. **Not a deviation, for the record: the provisioning requests of a new `User` ride the outbox.** `IdentityProvisioningRequested` and
   `AccountProvisioningRequested` are queue-routed domain events raised by `User.RequestProvisioning`, so they commit
   with the user. They are no longer sent to Service Bus after the save.

4. **Identity (password reset) and ConfigVault (expiry alert) still send directly to Service Bus.** They publish a
   notification request with a send-only credential scoped to that queue, there is no aggregate whose save they must
   commit with, and a failed send is logged (or retried by the job) without leaving the data inconsistent. They no
   longer reference `Andor.Communications.Contracts`: each owns a local record with the same JSON shape (ADR-0006).

5. **The Identity controllers do not extend `BaseController`.** Identity answers in its own envelope
   (`Andor.Identity.Contracts.DefaultResponse<T>`, same fields as the Foundation one, built by `AdministrationApi`) for the
   administration API, and in the status codes and `{ "error": "..." }` bodies that the sign-in clients read
   for the self-service endpoints (`OwnAccountController`, `InitialPasswordController`), which share their error codes with
   the OAuth token endpoint (`invalid_mfa_code`, `locked_out`…). `McpClientsController` follows RFC 7591 and must keep
   that error format. Moving them to `BaseController` would break those clients for no gain.

6. **Binary endpoints keep `File(...)` and `204`.** The avatar and thumbnail controllers extend `BaseController`, but the
   picture itself is not wrapped. Their JSON answers (the preferences of Communications, the thumbnail sharing flag,
   the "not an image" refusal) use the `DefaultResponse<T>` envelope; kenobi reads `data` from them.

7. **Larito's sessions (`AssistantSession`), the AI drafts (`AiDraft`), the document readings (`DocumentReading`), the document
   rules (`DocumentRule`) and the AI usage (`AiUsage`) are written through their repository, not through actors.**
   A session belongs to one user and is rewritten by one question at a time; a concurrency token (`Version`) makes a
   parallel write retry instead of overwrite, and the cleanup job only deletes. A draft is created once and deleted by
   the hourly job. A reading belongs to one user. A rule is replaced as a whole (last write wins). The usage has a concurrency
   token and a retry, so parallel uses add up. None raises domain events or touches a balance: the movements of a document
   are still saved by the account's actor.
   *Risk check:* none beyond a rare extra session (two first questions at the same instant) until the hourly job runs.

## Consequences

- The deviations are listed here so a reviewer does not re-open them; a change that makes any of them risky
  (for example a second writer of `User`) must revisit this ADR.
