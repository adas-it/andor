# ADR-0010: Plans, entitlements and account-scoped permissions

- **Status:** Accepted
- **Date:** 2026-11-18
- **Deciders:** Lucas Oliveira
- **Relates to:** ADR-0001, ADR-0003, ADR-0005, ADR-0007, ADR-0008, `Src/Shared/AuthorizationDomain`

## Context

Family Budget is sold as Free, Pro and Plus plans. The Admin Portal prototypes ("User groups" and "Plans")
configure a permission matrix (Budgets, Transactions, Categories, ... × View/Create/Edit/Delete) and, per plan, a
price, an active flag, usage limits and features.

Facts about the current system:

- There are two front ends. **kenobi** is the SaaS used by end users (Identity group `Users`). The **Admin Portal**
  is used by platform administrators (Identity group `Admin`) to manage users, message templates, plans, and so on.
- Identity groups (ADR-0007) are **global**. Inside the SaaS, access to a budget is **per budget**: the Budget
  context's `Account` aggregate has members (`AccountUser`) with a `PermissionType` of `Owner`, `Editor` or `Viewer`.
  These checks are hard-coded in `Account`.
- In this product, "budget" means the Budget context's `Account`: the shared ledger with its members, categories
  and financial movements. One user can own several budgets.
- `Andor.Authorizations.Domain` contained an unused stub (`LicenseType` Free/Standard/Premium/Enterprise hard-coded
  to `Enterprise`, an in-memory `AuthorizationDomain`), and `CurrentUserService` invented a random user id when
  `sub` could not be parsed.
- Goals, Tasks and future modules will also need to know what the customer bought.

## Decision

We separate four concepts and keep the plan out of the token.

1. **Groups (Identity, global).** `Admin` and `Users` decide **which front end and which platform operations** a
   person may use. `Admin` has full access to the Admin Portal and **no implicit access to any budget's data**. An
   administrator who uses kenobi is an ordinary user there.
2. **Account roles and permissions (per budget).** Inside a budget, the member's role (`Owner`, `Editor`, `Viewer`)
   maps to permissions from a fixed catalog (`AccountPermissions`). The "User groups" screen of the Admin Portal
   becomes **"Account roles"**: it configures that matrix for every budget. `Owner` is locked to all permissions.
   Actions are chosen per area instead of a generic CRUD (for example `reports.export`, `members.invite`,
   `billing.manage`). Creating a budget is not an in-budget permission: any `Users` member may create one, and only
   plan limits apply.
3. **Plans (new Subscriptions module).** `Plan` (stable `Code` such as `free`, `pro`, `plus`, name, active flag,
   default flag, versioned prices) lives in a new `Src/Subscriptions` module with its own schema. It is a separate
   module because Budget, Goals, Tasks and later modules all read it.
4. **Entitlements.** `PlanEntitlement` stores a typed value for a stable key from a code-defined catalog
   (`Entitlements`): a **feature** (`bool`) or a **limit** (`long`, or unlimited). The stored limit value is kept when
   the limit is switched to unlimited, so the screen can restore it. Unknown keys and wrong kinds are rejected.

**The subscription belongs to the paying user.** Each budget has one billing owner (by default its creator). The
budget's effective entitlements are the plan of its billing owner: resource → billing owner → subscription → plan.
A user without a running subscription gets the default plan (Free), which never exists in Stripe. Being invited into
someone else's budget does not use your own limits. Every member of a budget shares that budget's limits.

Each limit has a scope:

| Key | Scope | Counts |
|---|---|---|
| `budgets.max` | billing owner | budgets (not deleted) the user is billing owner of |
| `members.max` | budget | members + pending invites |
| `categories.custom.max` | budget | custom (non-template) categories |
| `transactions.monthly.max` | budget, monthly | financial movements created in the calendar month |
| `history.months` | budget | read filter only; nothing is deleted |
| `attachments.storage.mb` | billing owner | not enforced until attachments exist |

Features: `reports.export`, `reports.advanced`, `banking.auto_import`, `support.priority`. A key whose feature does not
exist yet is configured and exposed, and only enforced when the feature is built. There is no "bank accounts" limit
and no budget-level limit on payment methods.

**Authorization rule.** `Allowed = Authenticated ∧ MemberOfBudget ∧ RoleHasPermission ∧ PlanHasFeature`, plus
`current < limit` for creating something that has a limit. The budget comes from the route (`{accountId}`) or an
explicit query parameter, never from the token or a default. A non-member gets 404. A missing permission or
entitlement gets 403 with a distinct error code (`PermissionDenied`, `PlanFeatureRequired`, `PlanLimitReached`).

**Lowering a limit never deletes data.** Being over a limit is a valid state. It only blocks new resources.

**Tokens.** The JWT keeps `sub`, `aud`, scopes and `groups`. The plan is **never** a token claim, so a plan change
needs no new sign-in, and Identity never calls Stripe.

**Enforcement.**

- Endpoints declare a named operation (`[Authorize(Policy = "Reports.Export")]`). A policy provider resolves the
  name from one operation registry (permission + feature) into ASP.NET Core requirements and handlers. There are no
  per-plan policies.
- Limits are checked where the resource is written, not in the policy: inside the aggregate command that the actor
  runs (one command at a time per aggregate), with an optimistic concurrency token on the aggregate or usage
  counter, so concurrent requests on several replicas cannot pass the limit together. `budgets.max` uses a
  per-billing-owner usage counter, because new budgets are different aggregates.
- The role checks hard-coded in `Account` are replaced by the configurable matrix. `Account` keeps only the
  invariants: being a member, at least one `Owner`, and only an `Owner` grants `Owner`.

**Distribution and caching.** Subscriptions publishes `SubscriptionChanged` (per billing owner) and
`PlanCatalogChanged` (every plan's values, also once at every start) through its Outbox (ADR-0003). Until a consuming module has received the plans,
features are off (fail closed) but limits are not enforced, so a messaging outage does not stop budgets from being used;
the warning is logged. Each consuming module keeps a small local
projection (ADR-0005) plus an in-memory cache whose key contains the projection version, invalidated by those
events. Membership lookups are not cached, so a removed member loses access on the next request. The role matrix
is cached and invalidated when it is saved. With more than one replica we move to HybridCache with a shared L2 and
explicit removal.

**Admin changes.** Plans and the role matrix are saved as a batch with the version that was loaded; a stale version
is rejected, also when two replicas save at once (database concurrency token). They require the `Admin` group (the
`groups` claim) and the module's admin scope (`subscriptions.admin` for plans). Only Identity can re-check group
membership in its database (ADR-0007); other services rely on the token, which lives at most 15 minutes. Every saved
change set is kept in an append-only change log (who, when, what) next to the data, following the ADR-0008 rules. Deactivating a
plan hides it from new subscriptions and upgrades. Existing subscriptions keep running until cancelled. The default
plan cannot be deactivated and its price is always 0. A price change creates a new price version for new
subscriptions only. Stripe prices and existing subscriptions are not changed automatically.

**Stripe.** Administrators create monthly prices in Stripe and link them to plans on the Plans screen; the service
checks the Stripe price (exists, active, monthly, same amount and currency) and never creates or changes Stripe
prices. A Stripe price sells one local price only, and closed prices keep their link so subscribers on an old price are
still recognized. Users buy through Stripe Checkout and manage their subscription in the Stripe billing portal. The
local subscription changes only from webhooks: the signature is verified, the event id is recorded for idempotency, and
the subscription is **read again from Stripe** instead of trusting the event payload, so late, duplicated or
out-of-order events cannot restore an old state. An event about an older, ended Stripe subscription does not end the
running one; a running paid subscription replaces a manual grant; administrators cannot cancel or change a running paid
subscription (it is canceled in Stripe). The effective state is always resolved locally.

## Options considered

| Option | Pros | Cons |
|---|---|---|
| **A: global groups for the platform, roles per budget, plans in their own module, plan out of the token (chosen)** | No cross-family privilege; plan changes apply at once; Goals/Tasks reuse it | New module, projections and events to keep in sync |
| B: plans as Identity groups or roles | Reuses existing claims | Billing in the token, stale up to 15 min, needs new sign-in, Identity coupled to billing |
| C: subscription per budget | Simple lookup | `budgets.max` is circular; a user with several budgets would pay several times |
| D: subscription per new "household" entity | Clear billing unit | New concept that neither the backend nor kenobi has |
| E: query the Subscriptions API on every request (with cache) | No projection tables | Runtime coupling: requests fail when Subscriptions is down |

## Consequences

### Positive

- New plans, features and limits are data plus a catalog entry. Endpoints do not change.
- An administrator of the platform cannot read or change families' data through a group.
- Plan changes, cancellations and admin edits apply without a new token.

### Negative / accepted trade-offs

- Entitlements in consuming modules are eventually consistent (event lag) until the cache moves to HybridCache.
- The permission matrix no longer has the prototype's fixed "32 permissions": actions differ per area.
- Moving the role checks out of `Account` changes the domain tests that assert them.

### Follow-up

- Phase 1 (done): the Subscriptions module, see [Subscriptions domain](../../domains/subscriptions.md).
- Phase 2 (done): enforcement in Budget (projections, policies, `GET v1/me/entitlements?accountId=`), with `null` meaning
  unlimited.
- Phase 3 (done): limits where resources are created; `budgets.max` is guarded by a per-billing-owner quota row
  (concurrency token, retried on conflict), the other limits by the per-budget actor.
- Phase 4 (done): the Admin Portal screens "Plans" (`/plans`, one versioned batch save; a version conflict asks to
  reload) and "Account roles" (`/account-roles`, owner locked), both with change history, under the "Subscription" nav
  group. The portal BFF forwards `/api/plans` and `/api/account-roles` through the gateway with the admin's token
  (scopes `subscriptions.admin`, `accounts.admin`); the services authorize, validate and audit. There is a single
  administrator group, `Admin` (see ADR-0007).
- Phase 5 (done): Stripe Checkout, billing portal and verified, idempotent webhooks (see above and the
  [Subscriptions domain](../../domains/subscriptions.md)). Billing stays off until the ConfigVault secrets
  `stripe-api-key` and `stripe-webhook-secret` are set.
- Transfer of a budget's billing owner (owner leaves or hands over) needs its own design.
- ADR-0007 mentions "Free/Pro/Premium"; the plans are Free/Pro/Plus.
