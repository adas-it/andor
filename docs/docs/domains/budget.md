# Budget Domain

<details>
  <summary>Diagrama UML - Conta Corrente</summary>

![Conta Corrente](https://kroki.io/plantuml/svg/eNpJzC0KwjAUhu_9icRYH3b9xOs2bUsji6IjQjqAqz2dt6NfR29qlmvmeLyL6BLq3gDk4VylDiRzy9Cc6XX7BhfH8KY3MQxZSE1GCFRqKzKMnZPJN3KH_52P5DFwrTqWHTyTwUYF6B4weEF5xKjOkyS3pSmwDQGxhoK8Ce81GcLqEgGaEZ4un1jyXLZxLC9R1uMAOQUwQs1e11p4WnYXBp1g8A6ieI_5OYGGcf1ufoJK77EDVy4gNl9L6MmhSCVJ16vlL_fBAnu52A)

</details>

## Description

The Budget domain (project family `Andor.Accounts.*`, folder `Src/Budget`) owns **personal
cash management**: shared current accounts, the categories / sub-categories / payment methods
used to classify money, invitations to co-own an account, the **financial movements** (income
and expense entries) and the **CashFlow** monthly-balance projection built from them.

It is the largest write model in the platform. Every mutation goes through the `Account`
aggregate via an Akka.NET actor; reads are served by dedicated `*QueriesService` classes.

| Fact | Value |
|---|---|
| Deployable service | `accounts-api` (Aspire) |
| Public route prefix (reverse proxy) | `/accounts/*` → forwarded to the service with `/accounts` stripped |
| Controller base route | `v{version:apiVersion}/account` (and `v1/account/...`) |
| Actor system | `AndorAccountsSystem` |
| DB schema | `Accounts` (outbox: `AccountsOutbox`), context `AccountsContext` |
| Integration topic | `andor-accounts-events` (all `Account*` domain events) |

## Domain model

### `Account` — aggregate root (`AccountId`)

A shared ledger. Implements `ISoftDeletableEntity` (`IsDeleted`); the creating user is added
as an **Owner** member on creation.

| Field | Notes |
|---|---|
| `Id` (`AccountId`) | `uniqueidentifier`. |
| `Name` | `Name` value object. |
| `Description` | `Description?` value object. Today the REST layer stores the account **name** here (see *Known quirks*). |
| `Currency` | `Currency` entity, resolved from `CurrencyId` at creation; `CurrencyNotFound` if unknown. |
| `IsDeleted` | Soft-delete flag. |
| `LastUpdate` | UTC, bumped on every financial-movement add / edit / remove. |
| `Categories` | `AccountCategory[]` — categories attached to this account (ordered). |
| `SubCategories` | `AccountSubCategory[]` — sub-categories attached to this account (ordered). |
| `PaymentMethods` | `AccountPaymentMethod[]` — payment methods attached to this account (ordered). |
| `Members` | `AccountUser[]` — users with a `PermissionType` on the account. |
| `Invites` | `Invite[]` — pending / answered invitations. |

### Classification entities

`Category`, `SubCategory` and `PaymentMethod` each exist in two forms:

- **Template** (`IsTemplate` — `Owner`/`AccountId` is null): a global, reusable definition.
  Templates are what a fresh account is seeded with.
- **Custom** (owned by one `AccountId`): created ad-hoc for a single account.

| Entity | Key fields | Rules |
|---|---|---|
| `Category` | `Name`, `Description`, `MovementType` (`Type`) | `MovementType` cannot be `Undefined` (6000); name required (6001). |
| `SubCategory` | `Name`, `Description`, `CategoryId`, optional `DefaultPaymentMethodId` | Parent category must belong to the same account; a default payment method must belong to the account **and** share the category's `MovementType`. |
| `PaymentMethod` | `Name`, `Description`, `MovementType` (`Type`) | `MovementType` cannot be `Undefined` (7000); name required (7001). |

### `FinancialMovement` — entity under `Account` (`FinancialMovementId`)

One income or expense line. Implements `ISoftDeletableEntity`.

| Field | Notes |
|---|---|
| `Date` | When the movement occurs. May be in the past (this is a personal ledger, not a bank). |
| `Description` | Optional free text. |
| `SubCategoryId` / `SubCategory` | Classifies the movement. |
| `Type` (`MovementType`) | **Derived** from `SubCategory.Type` — never set directly. |
| `PaymentMethodId` / `PaymentMethod` | Must belong to the account and match `SubCategory.Type`. |
| `Value` | `decimal`, **must be > 0**. |
| `Status` (`MovementStatus`) | `Expected` (forecast) or `Accomplished` (settled). Defaults to `Expected`. |
| `IsDeleted` | Soft-delete flag. |

Validation: `Value > 0` (5000), `Date` at most 5 years in the future (5001; an installment, that plus one month per installment before it),
payment-method type must equal sub-category type (5006).

#### Discount and cashback

`Value` is always what was paid. A purchase (expense, not an invoice payment) may carry a `Discount`:

- `promotion`, `coupon`, `store_balance`: what was not paid. `GrossValue = Value + Discount.Value`; totalled as savings, never as spending.
- `cashback`: money that comes back later. Requires `ExpectedAt` (not before the purchase) and cannot exceed `Value`.
  The account keeps a **credit** movement (`IsCashbackCredit`, child of the purchase): a deposit on that day, planned until
  confirmed, on a non-card method. It enters the balance but is **not income**: in expenses, categories and budget
  actuals it counts as negative spending of the subcategory. It follows the purchase through edits and the trash, does not
  count in the plan's monthly transactions, and lists show it on the purchase (`cashbackOf`).

### `CashFlow` — read-model projection (`CashFlowId`)

A **projection**, not an aggregate: it raises no events and is never written by `Account`.
One row per `account × year × month` (`PeriodKey = year*100 + month`). Maintained solely by
`CashFlowProjectionConsumer`.

| Field | Meaning |
|---|---|
| `FinalBalancePreviousMonth` | Opening balance (previous month's closing balance). |
| `MonthRevenues` | Settled income this month. |
| `ForecastUpcomingRevenues` | `Expected` income this month. |
| `Expenses` | Settled expenses this month. |
| `ForecastExpenses` | `Expected` expenses this month. |
| `AccountBalance` | `RevenuesBalance − Expenses` (settled only). |
| `RevenuesBalance` (computed) | `MonthRevenues + FinalBalancePreviousMonth`. |
| `BalanceForecast` (computed) | `(RevenuesBalance + ForecastUpcomingRevenues) − (Expenses + ForecastExpenses)`. |
| `MonthlyDeficitSurplus` (computed) | `(MonthRevenues + ForecastUpcomingRevenues) − (Expenses + ForecastExpenses)`. |

### Enumerations

| Enum | Values |
|---|---|
| `MovementType` | `0 Undefined`, `1 MoneyDeposit`, `2 MoneySpending` |
| `MovementStatus` | `0 Undefined`, `1 Accomplished`, `2 Expected` |
| `PermissionType` | `0 Undefined`, `1 Viewer`, `2 Editor`, `2 Owner` — see *Known quirks* |

## Permissions

Authorization follows [ADR-0010](../architecture/adr/0010-plans-entitlements-and-account-permissions.md):
`Allowed = member ∧ role permission ∧ plan feature` (plus limits where resources are created, phase 3).

- **Endpoints** declare an operation: `[Authorize(Policy = AccountOperations.TransactionsCreate)]`. The shared
  `AccountOperationHandler` (`Andor.Authorizations.Application`) reads the budget id from the route
  (`{accountId}`/`{id}`) or `?accountId=`, then checks membership (`IAccountAccessResolver`, never cached), the role's
  permission (`IPermissionService`) and, when the operation has one, the plan feature (`IEntitlementService`).
  Not a member → **404**; missing permission → **403** code `16002`; missing plan feature → **403** code `16003`.
- **Role → permission matrix** (`Accounts.AccountRolePermission`) is configured in the Admin Portal
  (`GET`/`PUT v1/account-roles/{role}`, policy `accounts.admin`, audited in `Accounts.AccountRoleChange`). `Owner` is
  locked to every permission; the seed keeps the former behavior (editors write movements, categories and payment
  methods; only owners manage members, billing and settings).
- **Aggregate invariants** stay in `Account`: the actor must be a member (`UserNotMember`), only an Owner grants or
  removes the Owner role (`OnlyOwnerCanInviteMembers`), and at least one Owner remains (`AccountShouldHaveOneOwner`).
- **Billing owner**: `Account.BillingOwnerUserId` (the creator) is the paying user whose plan applies to the budget.
  The plan comes from local copies (`BillingOwnerSubscription`, `PlanEntitlementsSnapshot`) kept by
  `EntitlementsSyncConsumer` from the Subscriptions topic.
- `GET v1/me/entitlements?accountId=` returns the caller's role and permissions, the plan, features, limits (`null` =
  unlimited) and usage of that budget.

### Plan limits

Checked where the resource is created, with the plan of the budget's billing owner; refused with `PlanLimitReached`
(domain 3700, API 400 code `16004`, the inner message names the limit). Being over a limit after a downgrade is valid:
nothing is removed, only new resources are refused.

| Limit | Counted in | Checked by |
|---|---|---|
| `budgets.max` | the owner's budgets that are not deleted | `Account.NewAsync`; concurrent creations of one owner are serialized in the process (`BillingOwnerGate`) and across replicas by `Accounts.BillingOwnerQuota` (concurrency token read before the count, retried up to 5 times) |
| `members.max` | members + pending invites | `InviteMemberByEmail`, `InviteMemberByUser`, `LinkMember` |
| `categories.custom.max` | custom (non-template) categories | `CreateCustomCategory` |
| `transactions.monthly.max` | movements dated in the same calendar month as the new one | `AddFinancialMovement` |

Commands of one budget run one at a time in its `AccountActor`, which also resets the aggregate's notifications at the
start of every message (a refused command no longer makes later commands fail). Until the plans have arrived from
Subscriptions, limits are not enforced and features are off.

## Write model (actor flow)

`IAccountCommandsService` → `AccountManagerActor` → one `AccountActor` per `AccountId`
(`Manager → Actor → Stash` pattern). `AccountActor` loads the aggregate once, then serves:

| Command | State | Effect |
|---|---|---|
| `CreateAccountCommand` | `Loading` | Resolves the currency, `Account.NewAsync`, persists, raises `AccountCreatedDomainEvent`. |
| `SeedAccountDefaultsCommand` | `Ready` | Attaches all current template categories → payment methods → sub-categories (in that order). |
| `AddFinancialMovementCommand` | `Ready` | Builds a `FinancialMovement` from account-local sub-category/payment-method instances, validates, persists, raises `AccountFinancialMovementAddedDomainEvent`. |
| `EditFinancialMovementCommand` | `Ready` | One `...EditedDomainEvent`; when month, type or balance effect change it also carries the previous bucket so the CashFlow stays correct. |
| `DeleteFinancialMovementCommand` | `Ready` | Soft-deletes the movement, raises `AccountFinancialMovementRemovedDomainEvent`. |

The annual budget has its own pair: `IAnnualBudgetService` → `AnnualBudgetManagerActor` → one `AnnualBudgetActor` per
(`AccountId`, year), so saves of the same year run one at a time (see [Annual budget](#annual-budget-orcamento)).

## Endpoints

All under `v1/account`. JWT required (global fallback policy — no `[AllowAnonymous]` here).

### Accounts

| Method | Route | Body / Query | Description |
|---|---|---|---|
| `POST` | `/v1/account` | `AccountInput` | Create an account; caller becomes Owner. |
| `POST` | `/v1/account/{accountId}/seed` | — | Attach the current default templates to the account. |
| `GET` | `/v1/account` | `page`, `per_page`, `search`, `sort`, `dir` | Paginated list of the caller's accounts (`ListAccountOutput`). |
| `GET` | `/v1/account/{id}` | — | Single account (`AccountOutput`), `404` if not found. |
| `GET` | `/v1/account/{accountId}/cash-flow` | `year`, `month` (default: current) | `CashFlowOutput` for the period. |
| `GET` | `/v1/account/{accountId}/financial-summary` | `year`, `month` | `List<FinancialSummariesOutput>`. |
| `GET` | `/v1/account/{accountId}/category-summary` | `year`, `month` | `List<CategorySummariesOutput>`. |

### Financial movements

| Method | Route | Body | Description |
|---|---|---|---|
| `POST` | `/v1/account/{accountId}/financial-movement` | `RegisterFinancialMovementInput` | Register a movement (`FinancialMovementOutput`). |
| `PUT` | `/v1/account/{accountId}/financial-movement/{id}` | `ModifyFinancialMovementInput` | Edit a movement. |
| `DELETE` | `/v1/account/{accountId}/financial-movement/{id}` | — | Soft-delete a movement (`204`). |
| `GET` | `/v1/account/{accountId}/financial-movement/{financialMovementId}` | — | Single movement. |
| `GET` | `/v1/account/{accountId}/financial-movement` | `page`, `per_page`, `search`, `sort`, `dir`, `year`, `month` | Paginated list (`ListFinancialMovementsOutput`). |

### Classification (read-only today)

| Method | Route | Query | Description |
|---|---|---|---|
| `GET` | `/v1/account/{accountId}/category/{categoryId}` | — | Single category. |
| `GET` | `/v1/account/{accountId}/category` | `page`, `per_page`, `search`, `sort`, `dir`, `type` | Paginated categories. |
| `GET` | `/v1/account/{accountId}/sub-category/{subCategoryId}` | — | Single sub-category. |
| `GET` | `/v1/account/{accountId}/sub-category` | `page`, `per_page`, `search`, `sort`, `dir`, `category` | Paginated sub-categories. |
| `GET` | `/v1/account/{accountId}/payment-method/{paymentMethodId}` | — | Single payment method. |
| `GET` | `/v1/account/{accountId}/payment-method` | `page`, `per_page`, `search`, `sort`, `dir`, `type` | Paginated payment methods. |

### Annual budget

| Method | Route | Policy | Description |
|---|---|---|---|
| `GET` | `/v1/account/{accountId}/budget/{year}` | `Budgets.View` | `AnnualBudgetOutput` (`lines[].openingReserve` included). Never saved: `version: 0`, `lines: []` (200, not 404). |
| `PUT` | `/v1/account/{accountId}/budget/{year}` | `Budgets.Edit` | `SaveAnnualBudgetInput` (`version`, `lines` with optional `openingReserve`); replaces the whole year and answers like the GET, with the new version. |
| `GET` | `/v1/account/{accountId}/budget/{year}/payments` | `Budgets.View` + `Transactions.View` | `BudgetPaymentsOutput`: yearly expense recurring payments (realized, planned, projected), active series (`monthlyAmount`, `longInterval`, `nextMovementId`, `rule`), and monthly totals per subcategory. |
| `GET` | `/v1/account/{accountId}/budget/{year}/vs-actual` | `Budgets.View` + `Transactions.View` | `BudgetVsActualOutput`: planned vs realized per subcategory and month, including `openingReserve` and `fromSaved` (reserve used from earlier months on long-interval / opening-reserve expense lines). |

## Contracts

```csharp
// requests
record AccountInput(string Name, string CurrencyId);

record RegisterFinancialMovementInput {
    DateTime Date; string? Description; decimal Value;
    Guid SubCategoryId; int StatusId; Guid PaymentMethodId; Guid AccountId;
}
// ModifyFinancialMovementInput has the same shape.

// responses
record AccountOutput {
    string Id; string Name; string Description; bool Deleted;
    DateTime? FirstMovement; DateTime? LastMovement;
    List<ParticipantOutput> Participants;   // Id, FullName, Avatar, AvatarThumbnail, Status(Key,Name)
}

record FinancialMovementOutput {
    Guid Id; DateTime Date; string? Description; decimal Value;
    SubCategoryOutput SubCategory; MovementTypeOutput Type;
    FinancialMovementStatusOutput Status; PaymentMethodOutput PaymentMethod;
}

record CashFlowOutput {
    Guid Id; int Year; int Month;
    decimal MonthRevenues, FinalBalancePreviousMonth, ForecastUpcomingRevenues, RevenuesBalance,
            Expenses, AccountBalance, ForecastExpenses, BalanceForecast, MonthlyDeficitSurplus;
}
```

`StatusId` maps to `MovementStatus` (`1 = Accomplished`, `2 = Expected`).

## Business rules

- **Seeding is explicit and idempotent-by-intent.** A new account starts empty; templates are
  attached by `SeedAccountDefaultsCommand` (called automatically by `AccountCreatedConsumer`,
  or manually via `POST /{accountId}/seed`). Order matters: categories and payment methods
  must exist on the account before sub-categories, because `AddTemplateSubCategory` checks that
  the sub-category's category *and* its default payment method already belong to the account.
- **Everything a movement points at must belong to the same account** — sub-category, its
  parent category, and the payment method. The payment method's `MovementType` must equal the
  sub-category's.
- **Movement value must be strictly positive**; direction (income vs expense) comes from
  `MovementType`, not the sign.
- **Edits that change month or movement type are not in-place.** The actor turns them into a
  remove + add so the CashFlow projection (bucketed by `account × month × type`) can move the
  value between rows. Same-month, same-type edits raise `AccountFinancialMovementEditedDomainEvent`
  carrying both the previous and new value/status.
- **CashFlow cascades forward.** Because a movement can land in a past month, applying a delta
  re-anchors every later month that already has a row for the account.
- **Last Owner cannot be removed**, and only Owners manage membership and deletion.

## Domain error codes

### `Account` (3000–3699)

| Code | Name |
|---|---|
| 3001 | `AccountErrorOnDelete` |
| 3002 | `AccountShouldHaveOneOwner` |
| 3003 | `CurrencyNotFound` |
| 3100–3105 | `CategoryCannotBeNull`, `CategoryMustBeTemplate`, `CategoryAlreadyAdded`, `CannotAddDeletedCategory`, `UserNotMember`, `InsufficientPermissions` |
| 3209–3221 | `SubCategoryLimitReached`, `CategoryNameAlreadyExists`, `PaymentMethodNameAlreadyExists`, `TemplateCannotBeDeleted`, `HasMovements` (message = count), `PaymentMethodLocked`, `HolderNotMember`, `PaymentMethodKindNotAllowed`, `SubCategoryTypeMismatch`, `CategoryNotFound`, `SubCategoryNotFound`, `PaymentMethodNotFound`, `InvalidVisuals` |
| 3200–3208 | `SubCategoryCannotBeNull`, `SubCategoryMustBeTemplate`, `SubCategoryAlreadyAdded`, `SubCategoryCategoryNotInAccount`, `PaymentMethodShouldBeSameTypeAsCategory`, `SubCategoryPaymentMethodNotInAccount`, `SubCategoryCategoryNotFound`, `SubCategoryDefaultPaymentMethodNotFound`, `SubCategoryNameAlreadyExists` |
| 3300–3303 | `PaymentMethodCannotBeNull`, `PaymentMethodMustBeTemplate`, `PaymentMethodAlreadyAdded`, `CannotAddDeletedPaymentMethod` |
| 3400–3402 | `UserCannotBeNull`, `UserAlreadyMember`, `OnlyOwnerCanLinkMembers` |
| 3500–3505 | `InviteCannotBeNull`, `InviteAlreadyExists`, `OnlyOwnerCanInviteMembers`, `CannotInviteExistingMember`, `InviteNotFound`, `UserNotInvited` |
| 3600–3607 | `FinancialMovementCannotBeNull`, `FinancialMovementSubCategoryNotInAccount`, `FinancialMovementPaymentMethodNotInAccount`, `FinancialMovementCategoryNotInAccount`, `FinancialMovementPaymentMethodTypeMismatch`, `FinancialMovementSubCategoryNotFound`, `FinancialMovementPaymentMethodNotFound`, `FinancialMovementNotFound` |
| 3700 | `PlanLimitReached` |
| 3800 | `InvalidStartMonth` |
| 3900–3904 | `AnnualBudgetVersionConflict`, `AnnualBudgetSubCategoryNotInAccount`, `AnnualBudgetDuplicateSubCategory`, `AnnualBudgetInvalidAmounts`, `AnnualBudgetYearOutOfRange` |

### `Invite` (4001–4006)

| Code | Name |
|---|---|
| 4001 | `InviteNotActive` |
| 4002 | `InviteAlreadyAccepted` |
| 4003 | `CannotRejectAcceptedInvite` |
| 4004 | `InviteAlreadyLinkedToUser` |
| 4005 | `InviteNotLinkedToUser` |
| 4006 | `InviteMustHaveEmailOrUserId` |

### `FinancialMovement` validation (5000–5006)

| Code | Name |
|---|---|
| 5000 | `ValueMustBeGreaterThanZero` |
| 5001 | `DateCannotBeTooFarInFuture` |
| 5002 | `FinancialMovementCannotBeNull` |
| 5003 | `SubCategoryNotInAccount` |
| 5004 | `PaymentMethodNotInAccount` |
| 5005 | `CategoryNotInAccount` |
| 5006 | `PaymentMethodTypeMismatch` |

### `Category` (6000–6001) · `PaymentMethod` (7000–7001)

| Code | Name |
|---|---|
| 6000 | `Category.MovementTypeCannotBeUndefined` |
| 6001 | `Category.NameCannotBeNull` |
| 7000 | `PaymentMethod.MovementTypeCannotBeUndefined` |
| 7001 | `PaymentMethod.NameCannotBeNull` |

### Application layer (`AccountErrorCodes`, 14000–14002)

| Code | Name | HTTP |
|---|---|---|
| 14000 | `NotFound` | `404` |
| 14001 | `AccountValidation` | `400` |
| 14002 | `CurrencyNotFound` | `400` |
| 16004 | `PlanLimitReached` | `400` |
| 16005 | `ConcurrentChange` | `400` |
| 16006 | `NotMember` | `400` |
| 16020 | `SubCategoryNameTaken` | `400` |
| 16021 | `BudgetVersionConflict` (the client offers "Recarregar") | `400` |
| 16022 | `BudgetSubCategoryNotInAccount` | `400` |
| 16023 | `BudgetDuplicateSubCategory` | `400` |
| 16024 | `BudgetInvalidAmounts` | `400` |
| 16025 | `BudgetYearOutOfRange` | `400` |
| 16030–16044 | `SubCategoryLimitReached`, `CategoryNameTaken`, `PaymentMethodNameTaken`, `TemplateCannotBeDeleted`, `HasMovements`, `PaymentMethodLocked`, `HolderNotMember`, `PaymentMethodKindNotAllowed`, `SubCategoryTypeMismatch`, `CategoryNotFound`, `SubCategoryNotFound`, `PaymentMethodNotFound`, `InvalidVisuals`, `InvalidCardFields`, `PaymentMethodNotUsable` | `400` |

## Domain events

All published to topic **`andor-accounts-events`** with the event type as the message subject.

| Event | Raised when |
|---|---|
| `AccountCreatedDomainEvent` | Account created. |
| `AccountDeletedDomainEvent` | Account soft-deleted. |
| `AccountCategoryAddedDomainEvent` | Template or custom category attached. |
| `AccountSubCategoryAddedDomainEvent` | Template or custom sub-category attached. |
| `AccountPaymentMethodAddedDomainEvent` | Template or custom payment method attached. |
| `AccountMemberAddedDomainEvent` / `AccountMemberRemovedDomainEvent` | Membership change. |
| `AccountMemberInvitedDomainEvent` | Invitation created (by user id or email). |
| `AccountMemberInviteAcceptedDomainEvent` / `AccountMemberInviteDeclinedDomainEvent` | Invite answered. |
| `AccountInviteUserLinkedDomainEvent` | A pending e-mail invite got linked to a new user id. |
| `AccountFinancialMovementAddedDomainEvent` | Movement added — carries `Value`, `Status`, `Type`, `Date`, ids. |
| `AccountFinancialMovementRemovedDomainEvent` | Movement removed — carries `Value`, `Status`, `Type`, `Date`. |
| `AccountFinancialMovementEditedDomainEvent` | In-place edit — carries previous **and** new `Value`/`Status`. |

## Integration (consumers hosted by `accounts-api`)

| Consumer | Listens to | Action |
|---|---|---|
| `AccountProvisioningConsumer` | `request-account-creation` queue (sent by `Andor.Users.Service` after it creates a User) | Auto-creates a personal `Account` (`"Conta de {name}"`, currency `BRL`) for the new user. |
| `AccountCreatedConsumer` | `andor-accounts-events` (`AccountCreatedDomainEvent`) | Runs `SeedAccountDefaultsCommand` to attach the default templates. |
| `CashFlowProjectionConsumer` | `andor-accounts-events` (`...Added` / `...Removed` / `...Edited`) | Maintains the monthly `CashFlow` rows: apply / reverse / reverse-then-apply, then cascades the balance forward and pushes the change to the account's screens. |
| `MovementHistoryConsumer` | subscription `accounts-movement-history` (events with `MovementHistory`) | Writes `FinancialMovementEvent` (once per entry id). |
| `AccountHistoryConsumer` | subscription `accounts-account-history` (events with `AccountHistory`) | Writes `AccountEvent` (once per entry id). |
| `MovementNoticesConsumer` | subscription `accounts-movement-notices` (reverted edit, import) | Sends the notices to Communications' `request-notification` queue. |
| `CardInvoicesConsumer` | subscription `accounts-card-invoices` (`AccountClassificationChangedDomainEvent` with `ClosingDay`) | Sends `ReassignCardInvoicesCommand`: the card's purchases go to the invoices of its closing day. |

Each change of a movement raises **one** domain event, and each consumer does a single job from it. The history is
therefore written just after the save (the screens get a second real-time push when the row is there). A save only
reads and writes the parts of the aggregate its pending events changed (`AccountChanges`): a movement never touches
categories, payment methods, members or invites.

## Persistence

- Schema `Accounts`, one table per entity (`Account`, `AccountUser`, `AccountCategory`,
  `AccountSubCategory`, `AccountPaymentMethod`, `Category`, `SubCategory`, `PaymentMethod`,
  `Invite`, `FinancialMovement`, `CashFlow`, `Currency`, `AnnualBudget`, `AnnualBudgetLine`).
- Transactional outbox in schema `AccountsOutbox`, relayed by the shared `OutboxDispatcher`.
- Migrations: `Src/Budget/Andor.Accounts.Infrastructure/Migrations` (context `AccountsContext`).

## Known quirks / gaps

- **`AccountController.CreateAsync` stores the account name as its description**
  (`new Description(input.Name)`), so `AccountOutput.Description` echoes the name until a real
  description field is added to `AccountInput`.

## Custom categories, sub-categories and payment methods

`Account.CreateCustomCategory` / `CreateCustomSubCategory` / `CreateCustomPaymentMethod` existed
on the aggregate but had no HTTP surface until now — only template attachment
(`AddTemplateCategory` etc., via `SeedAccountDefaultsCommand`) was wired. Each now has a `POST`:

| Verb | Route | Action |
|---|---|---|
| `POST` | `v1/account/{accountId}/category` | `CreateCustomCategoryCommand`, from `CreateCategoryInput` (`Name`, `Description`, `TypeId`). |
| `POST` | `v1/account/{accountId}/sub-category` | `CreateCustomSubCategoryCommand`, from `CreateSubCategoryInput` (`Name`, optional `Description`, `CategoryId`, optional `DefaultPaymentMethodId`). Answers the created `SubCategoryOutput` (with its `id`, chosen up front by the command). A name already used by a non-deleted subcategory of the same category (case-insensitive) fails with `SubCategoryNameAlreadyExists` (3208 → 16020). The `AccountActor` resolves the `Category`/`PaymentMethod` domain objects off the already-loaded `_account.Categories`/`PaymentMethods` before calling the domain method, failing fast with `SubCategoryCategoryNotFound` / `SubCategoryDefaultPaymentMethodNotFound` (3206/3207) if either id doesn't belong to the account. |
| `POST` | `v1/account/{accountId}/payment-method` | `CreateCustomPaymentMethodCommand`, from `CreatePaymentMethodInput` (`Name`, `Description`, `TypeId`). |

**Persistence bug found and fixed while wiring this up**: `CommandsAccountRepository.PersistAsync`'s
child reconciliation only ever marked the join row (`AccountCategory`/`AccountSubCategory`/`AccountPaymentMethod`)
as `Added` — never the master `Category`/`SubCategory`/`PaymentMethod` row itself. That was
invisible as long as the only caller was template attachment (the master row already exists,
seeded separately); a *custom* create needs the master row inserted too, or the join row ends up
pointing at nothing and the category silently disappears from the next `Include`-based read.
Fixed by reconciling the master entities the same way, scoped to the ids the account now
references (see the three `ReconcileChildStatesAsync` calls added after each join-table one).

## Categorias e formas de pagamento

Spec `specs/categorias-pagamentos/IMPLEMENTACAO.md`. All under `v1/account/{accountId}`.

| Method | Route | Policy | Notes |
|---|---|---|---|
| `GET` | `.../category` | `Categories.View` | Effective name/icon/color (template overrides), `isTemplate`, `subCategoryCount`. Empty → `[]`. |
| `POST` | `.../category` | `Categories.Create` | `{ name, description?, typeId, avatar?, color? }` → the created `CategoryOutput`. Repeated name in the type → 16031. |
| `PUT` | `.../category/{id}` | `Categories.Edit` | `{ name, description?, avatar?, color? }`. Template → override on `AccountCategory`. Type never changes. |
| `DELETE` | `.../category/{id}` | `Categories.Delete` | Soft delete with its subcategories. Template → 16033; with movements → 16034 (`innerMessage` = count). |
| `GET` | `.../sub-category` | `Categories.View` | Effective name and suggested payment method, `isTemplate`. |
| `POST` | `.../sub-category` | `Categories.Create` | Up to 20 per category (16030); repeated name → 16020. |
| `PUT` | `.../sub-category/{id}` | `Categories.Edit` | `{ name, description?, categoryId, defaultPaymentMethodId? }`. A custom one may move to a category of the same type (16038) with room. Template → name/suggestion overrides on the link. |
| `DELETE` | `.../sub-category/{id}` | `Categories.Delete` | Same rules as the category. |
| `GET` | `.../payment-method` | `PaymentMethods.View` | `kind`, card fields, `holder { userId, name, initials }`, `color`, `isActive`, `isTemplate`, `isLocked`, `isAvailable` (Pix outside BRL = false), `usageCount`, `openInvoice { year, month, from, to, dueDate, used }`. Only active unless `?includeInactive=true`; `?kind=` filter. |
| `POST` | `.../payment-method` | `PaymentMethods.Create` | `{ name, description?, kind, closingDay?, dueDay?, limit?, holderUserId?, color? }` (`typeId` ignored). `InvoicePayment` or Pix outside BRL → 16037; holder not a member → 16036; card days/limit → 16043. |
| `PUT` | `.../payment-method/{id}` | `PaymentMethods.Edit` | Same fields, kind never changes. Template → name override only. Locked → 16035. |
| `PATCH` | `.../payment-method/{id}/active` | `PaymentMethods.Edit` | `{ isActive }`. Locked → 16035. |
| `DELETE` | `.../payment-method/{id}` | `PaymentMethods.Delete` | Template → 16033, locked → 16035, used → 16034 (count). Clears the subcategory suggestions. |

- **`PaymentMethodKind`:** `Cash=1, Debit=2, Credit=3, Pix=4, Transfer=5, AutomaticDebit=6, Boleto=7, WithheldAtSource=8,
  InvoicePayment=9`. `InvoicePayment` ("Pagamento de fatura") is a system template: locked, not creatable.
  `PaymentMethod.Type` (entrada/saída) is discontinued: no longer checked against the category in subcategories or
  movements.
- **Cards:** a card is a payment method with `Kind = Credit` (`ClosingDay`, `DueDay` 1–31 required; `Limit` ≥ 0;
  `HolderUserId` a member; `Color`). `InvoicePeriod` (domain): the invoice is the **closing month**; a purchase up to the
  closing day (inclusive) is in that month's invoice, after it in the next; a closing day beyond the month is its last
  day; due date in the closing month when `dueDay > closingDay`, else the next. Changing a card's closing day puts its
  purchases in the invoices of the new day (`InvoiceReassignment`, run by `CardInvoicesConsumer` from the edit's event):
  each in the invoice of its date; an installment purchase without the bank's plan as a whole, from its first date, one
  invoice per installment; purchases in an invoice already paid (before or after) stay. An invoice chosen by hand is
  recalculated too. Each moved purchase gets an edit in its history (`originDetail = card_closing_day`).
- **Card credit carried forward:** what is paid beyond an invoice (or beyond the bank amount, when that is higher) is
  taken off the card's following invoices until used up, as is a negative invoice. It is computed on read
  (`InvoiceCredit`), never stored. The dashboard returns `carriedCredit` and `excess` per invoice; an invoice is settled
  for edits only when it also has a payment of its own.
- **Templates:** overrides live on the links (`AccountCategory.DisplayName/Avatar/Color`,
  `AccountSubCategory.DisplayName/DefaultPaymentMethodId`, `AccountPaymentMethod.DisplayName/IsActive`); the shared template
  rows never change.
- **Names:** repeated names (case-insensitive, deleted ones aside) are rejected per type (categories), per category
  (subcategories) and per account (payment methods).
- **Members:** `MemberProfile` keeps display names from the Users `UserCreatedDomainEvent` (subscription
  `accounts-member-profiles` on `andor-users-events`).
- **Migration `CategoriesAndPaymentMethods`:** new columns; `Kind` inferred for existing methods (unrecognised →
  `Transfer`, listed in `Accounts.PaymentMethodKindBackfill`); templates `payment_method_pix`, `payment_method_boleto`,
  `payment_method_invoice_payment` linked to every account; duplicated "Dinheiro"/"Transferência" templates unified
  (movements, suggestions and links repointed; the leftover link of accounts that had both is removed).

## Movimentos (lista, histórico, lixeira, anexos)

- **Forma do movimento:** `Name` (obrigatório, ≤120) + `Description` opcional; ou uma `SubCategoryId`, ou de 2 a 20
  `Lines` (`FinancialMovementLine`) do mesmo tipo que somam o valor. `Type` é guardado (vem da categoria). Compra no
  cartão (`Kind = Credit`) cai na fatura do mês de fechamento (`InvoicePeriod.ForPurchase`), não afeta o saldo e tem
  status pela data. Pagamento de fatura (`Kind = InvoicePayment`) não tem categoria e aponta para cartão + mês.
- **Autoria e origem:** `Created/Updated/Deleted By/At`, `Origin` (manual, mobile, importação PDF/planilha, recorrência,
  sistema) + `OriginDetail` (ex.: nome do arquivo). `EditedByOther` = última edição de outro membro.
- **Histórico** (`FinancialMovementEvent`, append-only, gravado pelo `MovementHistoryConsumer` a partir do evento): created, edited (com o estado
  anterior em `BeforeJson`), status_changed, attachment_added/removed, deleted, restored, reverted. Só a última edição
  não revertida pode ser desfeita (`POST /{id}/history/{eventId}/revert`), desde que o movimento ainda esteja como
  essa edição o deixou; quem tinha editado recebe um aviso.
- **Lixeira:** `DELETE` é soft delete; `POST /{id}/restore` até 30 dias; `FinancialMovementPurgeJob` (a cada 6 h, chama o `IMovementTrashService`) apaga de vez depois
  (linhas, histórico, anexos e arquivos).
- **Anexos:** `POST /{id}/attachments` (multipart `file` + `kind` = invoice|receipt|other; JPG/PNG/HEIC/PDF ≤10 MB),
  `GET`/`DELETE /{id}/attachments/{attachmentId}`. Blob privado (`movements-blob-connection`), cota
  `attachments.storage.mb` somada por billing owner. Comprovante num movimento previsto já vencido o marca realizado
  (evento `status_changed` de origem sistema).
- **Lista:** `GET /financial-movement?year&month&search&memberId&payment=card|account|<id>&status&audit=edited_by_others|deleted`
  devolve `items` + `summary` (mês, filtrado, contagens de auditoria). Relatórios somam pelas linhas e ignoram
  pagamentos de fatura; o cash flow ignora compras no cartão (`AffectsBalance`).
- Erros de domínio 5007–5018; da API 16050–16065.

## Importação por IA ("Importar de PDF")

- `POST /financial-movement/ai-draft` (multipart `file`: PDF/JPG/PNG/WEBP ≤10 MB, ≤10 páginas) → `{ draftId, draft,
  warnings, usage, fromCache }`. `DELETE /ai-draft/{draftId}` descarta; `GET /ai-draft/status` → `{ enabled, used,
  limit }`. A IA nunca grava movimento: o `POST /financial-movement` com `draftId` salva, liga o arquivo como anexo
  (Fatura, ou Comprovante) e marca a origem `pdf_import_ai` com o nome do arquivo.
- `IDocumentExtractor` (Application/Ai) → `AnthropicDocumentExtractor` (Infrastructure/Ai, SDK oficial `Anthropic`,
  structured outputs com o schema da spec §1.3). O contexto enviado tem só ids e nomes: subcategorias com tipo, formas
  ativas com `kind` (cartão = `credit`, com fechamento/vencimento), moeda e até 50 estabelecimentos conhecidos.
- `MovementDraftBuilder` valida: ids fora do contexto viram null, linhas que não somam caem para uma categoria, datas
  fora de ±2 anos saem, confiança < 0.6 não preenche (com aviso), moeda diferente avisa; fatura com vencimento futuro
  é prevista no vencimento; no cartão o status vem da data e a fatura do fechamento.
- Cache por SHA-256 do arquivo + conta (24 h, `AiDraft`, blob em `ai-drafts/`); `AiDraftCleanupJob` (chama o `IAiDraftsCleanupService`) apaga os vencidos.
  Cota `ai.imports.monthly` (escopo responsável pela cobrança; Free 15, Pro 300, Plus ilimitado) contada em `AiUsage`
  só quando a chamada dá certo, com tokens e modelo para acompanhar o custo. Com `ai.credits.monthly` definido no plano, os
  créditos substituem essa cota (ver [assistant.md](assistant.md#credits)).
- As regras de documentos da conta ([assistant.md](assistant.md#rules-about-documents-lemis-memory)) são aplicadas ao rascunho
  em código, também quando ele vem do cache. A resposta traz `appliedRules`, e `POST /ai-draft/{draftId}/rebuild` com
  `ignoreRuleIds` refaz o rascunho sem elas, sem chamar a IA.
- **Pergunta sobre itens fora do comum** (`question`): a mesma leitura devolve `oddItems`, os itens que não são o que a loja
  mais vende (perfume no supermercado), cada um com grupo, valor e subcategoria. `OddItems` (código, não a IA) decide: no
  máximo uma pergunta por documento, sobre o grupo de maior valor, a partir de 5,00 e de 20% da compra, e só se a resposta mudar
  a categoria. Não pergunta em compra já dividida, com saldo da loja, com mais de uma forma de pagamento ou parcelada, nem quando
  uma regra do fornecedor (`single_line`, `split_by_service`) ou do grupo (`item_group`) já resolve. A resposta só muda o
  formulário; a regra é gravada à parte. Os nomes dos itens ficam só na proposta cifrada (`ProposalJson`), não no rascunho.
- **Holerite** (`documentType = payslip`): a IA devolve o bruto (`value`) dividido nos itens de receita (`lines`, que podem
  vir sem subcategoria), os descontos (`withholdings`, cada um com subcategoria de despesa quando houver) e o líquido do
  documento (`netValue`); o servidor confere bruto − descontos = líquido (aviso `payslip_totals_mismatch`) e indica a
  forma "Retido na fonte" da conta (`withholdingPaymentMethod`, aviso `no_withheld_method` se não houver).
  `POST /ai-draft/{draftId}/movements` grava tudo de uma vez (tudo ou nada, idempotente pelo `draftId`): a receita bruta
  e uma despesa por desconto, origem `pdf_import_ai`; o arquivo vira anexo da receita. O saldo muda pelo líquido e cada
  desconto entra na sua categoria. O schema tem 15 parâmetros com união (limite da API: 16).
  The movements of one payslip share `PayslipId` (also per month when they repeat). Deleting, restoring, changing the
  date or status and starting or stopping to repeat one of them applies to all. The movement list shows one row: the
  main (largest) income with `payslip.net` and `payslip.deductions`; another income (a meal card) keeps its own row, and a
  filter that leaves part of a payslip out shows the matching movements one by one. Totals are unchanged.
  The app edits it as one thing: `GET /financial-movement/{id}/payslip` lists its movements (from any of them) and
  `PUT /financial-movement/{id}/payslip` takes the date, status and repetition of the payslip, the lines changed or added
  (`movements`, without `id` = new) and the ones taken out (`removedIds`), all or nothing. With `applyToFuture` the next
  planned months get the same lines. An income must remain (`16218`). A line taken out does not come back when the whole
  payslip is deleted and restored.
- Erros da API 16066–16072 (arquivo, páginas, cota, não configurada, indisponível, ilegível, rascunho expirado).

## Repetição (regras de recorrência) e autocompletar do nome

- `RecurringMovement` (tabela própria, por conta): modelo do movimento (nome, valor, subcategoria ou linhas, forma,
  cartão, descrição), `DayOfMonth`, `StartMonth`, `EndMonth`, `IsActive`, autoria e colunas escalares da regra
  (`Unit` = `day|week|month|year`, `Interval` = `1..99`, `WeekdaysMask`, `MonthBy` = `dayOfMonth|nthWeekday`,
  `WeekOrdinal` = `1..4|-1`, `StartDate`, `EndDate`, `OccurrenceCount`). O objeto de valor puro `RecurrenceRule` calcula
  ocorrências em `DateOnly` sem relógio; registros legados (nulos) continuam equivalentes a mensal a cada 1 mês.
- `FinancialMovement.RecurrenceDate` guarda a data original da ocorrência (chave lógica `RecurrenceDate ?? Date`, índice
  filtrado em `(AccountId, RecurrenceId, RecurrenceDate)`). O `RecurringMovementJob` (diário, no accounts-api, chama o
  `RecurringMovementsRunner`) mantém a janela de 3 meses de forma idempotente por `(RecurrenceId, occurrenceDate)`: uma
  ocorrência movida de dia ou enviada à lixeira não volta a ser gerada (a purga da lixeira preserva movimentos com
  `RecurrenceId != null` dentro da janela de geração).
- `POST /financial-movement` aceita `repeat` (`{ unit, every, weekdays?, monthBy?, endDate?, count? }`) ou o legado
  `repeatMonthly: true` (equivalente a `{ unit: "month", every: 1, monthBy: "dayOfMonth" }`), cria a recorrência, liga o
  movimento (`RecurrenceId`, `RecurrenceDate`) e gera as próximas ocorrências na janela de 3 meses. Se a data informada
  não pertencer à regra (ex.: semanal por dia da semana), o sistema ajusta para a próxima ocorrência válida.
- `PUT /financial-movement/{id}` com `repeat` / `repeatMonthly` e `applyToFuture`:
  - `repeat` ausente e `repeatMonthly: null` mantém a recorrência; `repeatMonthly: false` para a recorrência a partir
    desta ocorrência (remove previstas futuras não editadas).
  - Alteração de valor/nome/categoria com `applyToFuture: true` atualiza o modelo e as previstas futuras; mudança de regra
    encerra a série anterior antes desta ocorrência e inicia uma nova série preservando a âncora/contagem restante (com
    suporte a desfazer via `MovementState`).
  - `DELETE /financial-movement/{id}?scope=following` encerra a recorrência antes desta ocorrência e remove esta e as
    próximas previstas. `GET/DELETE /recurring-movement/{id}` consulta ou para.
  - Holerite (`PayslipId != null`) aceita apenas repetição mensal (`month`, `every: 1`, `monthBy: "dayOfMonth"`) → 16217;
    regra inválida, incompatível (`repeat` + `repeatMonthly: false`), ou usada em transferência/parcelado/rateio/crédito
    no cartão → 16216.
- Todas as saídas de movimento (`FinancialMovementOutput`) incluem o bloco `repeat` (carregado em lote nas listagens) e
  `RecurringMovementOutput` expõe os campos da regra.
- Erros da API: `16216` (`RepeatRuleInvalid`, domínio `5037`) e `16217` (`RepeatPayslipMonthlyOnly`, domínio `5038`).
- `GET /financial-movement/name-suggestions?q=` → até 5 nomes dos últimos 12 meses (comparados em maiúsculas), os mais
  usados primeiro, cada um com o último movimento como modelo (`template`), a contagem e o dia do mês.

## Importar movimentos (planilha)

- `GET /financial-movement/import/template?format=xlsx|csv&lang=pt-BR|en|es` (sem `lang`: `Accept-Language`, depois
  pt-BR). O .xlsx parte do modelo-base do idioma (`Import/Templates/movimentos.{lang}.xlsx`, embutido, gerado por
  `tools/ImportTemplateGenerator` a partir de `movimentos.{lang}.texts.json`) e recebe a aba "Listas" oculta: categorias,
  subcategorias por categoria (nomes definidos `SUB_n`, validação dependente por `INDIRECT`), formas ativas sem
  "Pagamento de fatura" (cartões como "Crédito {nome}"), tipos e status, além da linha "Conta · Moeda · Gerado em".
  Nomes de template (chaves i18n) saem traduzidos por `labels.{lang}.json`, cópia das mensagens do Kenobi.
- `POST /import/preview` (multipart `file`, .xlsx/.csv, ≤5 MB, ≤500 linhas, sem macros): lê qualquer um dos 3 idiomas,
  com colunas em qualquer ordem e cabeçalho até a linha 5. Não grava nada. Subcategoria vazia = a mais usada da
  categoria (AUTO); sem categoria ou forma, sugestão pelo histórico do nome normalizado (`MovementNames.Normalize`,
  o mesmo de `name-suggestions` e do contexto da IA); fatura do cartão pelo fechamento; status pela data; duplicados no
  banco (data + nome normalizado + valor) e no próprio arquivo; exemplos do modelo ignorados.
- `POST /import` com `Idempotency-Key`: revalida e grava tudo pelo `ImportFinancialMovementsCommand` (tudo ou nada; 400
  com `data.errors` = `{ line, field, message }`). Cada movimento: origem `spreadsheet_import`, arquivo em
  `OriginDetail`, `ImportBatchId`, autor = quem importou, evento de histórico. A mesma chave devolve o mesmo resultado
  (`ImportBatch`). Levanta `AccountFinancialMovementsImportedDomainEvent`.
- Erros da API 16080–16086.

## Annual budget (Orçamento)

`AnnualBudget` (`AnnualBudgetId`) is the yearly plan of an account: one per (`AccountId`, `Year`), unique index on both.
It stores a planned amount **per subcategory and month** (`AnnualBudgetLine`: `SubCategoryId` + `M01`…`M12` +
`OpeningReserve`, `decimal(18,2)`); category and section (income/expense) totals are sums computed by the client.

- **`Version`** (concurrency token): 0 while never saved, +1 on each save. `PUT` sends the version it loaded; another one
  fails with `AnnualBudgetVersionConflict` (16021). Two instances saving the same year are caught by the token too.
- **`Replace(expectedVersion, lines, usableSubCategories, userId)`** replaces the whole year: each line needs exactly 12
  amounts, `0 ≤ amount ≤ 9 999 999 999.99`, at most 2 decimals; no repeated subcategory; every subcategory must be usable
  by the account now (custom or linked template, not deleted). `OpeningReserve` is optional on input: `null` preserves
  the stored value, `0` clears it, and negative or >2-decimal values fail with `AnnualBudgetInvalidAmounts` (16024).
  Lines with 12 zeros are dropped unless `OpeningReserve > 0`, and an active subcategory omitted from the PUT that has
  `OpeningReserve > 0` is preserved with 12 zeros and its opening reserve (CA-28). Raises
  `AnnualBudgetSavedDomainEvent` (`AccountId`, `Year`, `Version`, `LineCount`).
- **Reserve & payments (`GET /budget/{year}/payments`)**: loads the year's movements and active recurrences in 2 SQL
  queries, reuses `BudgetActualsQueries` counting rules (realized + planned + projected, splits by line, cashback
  subtracts, transfers and invoice payments excluded), omits locked months, and returns `series` (`monthlyAmount`,
  `longInterval`, `nextMovementId`) and `payments` for expense subcategories. `ReserveCalculator` computes monthly
  `Saved`, `Short`, `FromSaved`, `FirstShort`, and `NeededOpening`.
- **Budget x Actual & Dashboard (`GET /budget/{year}/vs-actual`, `GET /dashboard`)**: for expense subcategories with a
  long-interval active recurrence in the year or `OpeningReserve > 0`, `fromSaved[m]` is computed over realized amounts
  via `ReserveCalculator` (`min(setAsideBefore, max(0, actual − planned))`). Other subcategories return `0`; future and
  locked months return `null` (locked months count as `0` in the reserve calculation). "Over budget" compares actual
  against `planned + fromSaved` (without changing `planned` or `actual`). In year/accumulated totals, months already
  compensate each other, so only `ReserveCalculator.FromOpening(opening, Σ planned, Σ actual)` adds per line (never sum
  monthly `fromSaved`). Dashboard exposes `budget.fromSaved` and `budget.top[].fromSaved`, and `BudgetRules.IsOver` /
  `UsageRatio` compare against `planned + fromSaved`.
- **Account export (`AccountExporter`)**: includes the `"Já guardado"` column on the `"Orçamentos"` sheet.
- **Year range:** from `Account.StartYear − 1` (current year − 1 without a start) to current year + 5
  (`AnnualBudgetYearOutOfRange`, 16025), for both GET and PUT.
- **Deleted subcategories:** a subcategory soft-deleted after it was planned keeps its line. The GET returns it with
  `deleted: true` plus its old `name` and `categoryId` (the subcategory list no longer has them), so the client shows it
  read-only and the totals don't change silently. A PUT may send it back only unchanged; leaving it out (or zeroing it)
  removes it.
- Planned values only: the actual amounts and the "planned x actual" view are a later step.

## Card cash advances

An advance is a transfer, and its optional fee an expense in bank fees that is its child. The two are one row of the list
(the totals and category reports still count the fee); a filter that leaves the advance out shows the fee by itself. The
date, card and invoice of the fee are the advance's: editing or reverting the advance moves the fee in the same unit of
work, and a change of those fields on the fee is refused. The `PUT` of the advance takes `fee`: a value sets it,
zero removes it.

An advance can be repaid in installments (`installments` on its `POST`). The money still enters the balance once, and
the advance is on no invoice; each installment is a card expense in bank fees, child of the advance, that gives back a
part of it (`advanceRepayment.principal`, shared in proportion to the amounts). Only what is above that part counts as
spending. The installments add up to at least the amount advanced. The card cannot be changed afterwards; the amount can: the `PUT` takes the new amount with `plan`, the installments shared out again (the paid ones keep theirs), and the advance is shared over their new values. The new amount needs installments that still give it back, with or without a `plan`.

## Installment purchases

A card expense can be bought in 2–120 installments (`POST .../financial-movement` with
`installments: { count, plan? }`; `value` is the total). All the movements are created in one unit of work, share a
group id and are numbered 1..N:

- without a `plan`, movement *i* is dated *i − 1* months after the purchase (the last day of the month when the day does
  not exist) and goes to the card invoice *i − 1* months after the first one; the value is split in cents and the
  remainder goes to the first;
- with the bank's `plan` (`[{ number, date, value }]`: numbers 1..N, dates that never go back, positive values) each
  movement takes that date and value and goes to the invoice its date falls in, so two may share one. The AI draft
  returns it as `installmentPlan` when the document prints the schedule;
- a discount stays in the first movement. A split by category and a recurrence cannot be in installments; a cash
  advance in installments has its own rule (above).

`PUT` and `DELETE` take `?scope=following` to include the later installments of the series (the default is only that
one). An edit of the following ones changes what was bought (name, category, card, and the value only when the edit
changed it), not when each one is paid.
`GET .../financial-movement/{id}/installments` returns the series, and the `PUT` of one of them takes
`plan: [{ number, date, value }]` to change dates and amounts of the others in the same unit of work.
The output has `installment: { number, total, groupId, groupTotal }`, where `groupTotal` adds up the live movements.

## Invites

`InvitesController` (`v1/account/{accountId}/invites`) exposes the invite lifecycle that already
existed on the `Account` aggregate:

| Verb | Route | Action |
|---|---|---|
| `POST` | `.../invites` | Creates an invite, by e-mail (`InviteMemberByEmailCommand`) or by an existing `UserId` (`InviteMemberByUserCommand`) depending on which field of `InviteInput` is set. |
| `GET` | `.../invites` | Lists the account's invites (`IAccountQueriesService.GetInvitesAsync`). |
| `POST` | `.../invites/{inviteId}/answer` | Accepts or rejects (`AnswerInviteInput.Accept`) via `AnswerInviteCommand`. |

`Account.RespondInvite` now adds the invitee as a member synchronously (with the invite's own
`Permission`) instead of requiring a separate `LinkMember` call — there is no domain-event handler
for this; see `Account.AddMemberRecord`, shared with `LinkMember`.

`PermissionType.Editor`/`Owner` no longer share a key (`Owner` is `3`); see migration
`FixPermissionTypeOwnerKeyCollision` for the one-time data fix this required. `InviteId` also
gained a `ToString()` override (it was missing, unlike `AccountId`/`UserId`), since the
`{inviteId:guid}` route depends on it serializing as a plain GUID.

## Next steps

- Wire a Communications producer for the already-seeded `account-invite` rule/template (see
  `Andor.Communications.Infrastructure`'s `SeedRealTemplates` migration) so creating an invite by
  e-mail actually sends one.
- Bridge Onboarding/signup with pending e-mail invites: today, verifying a new signup never checks
  for a pending `Invite` for that e-mail and calls `LinkUserToInvite` automatically.
- Document `FinancialSummariesOutput` / `CategorySummariesOutput` and the `/ws` protocol.

## Lemi: planned movements that realize themselves

- A movement has `autoRealize` (planned only). Default on creation: `true` for an automatic debit method, `false` for the others
  (the dialog then reminds the person to schedule it); an edit without the field keeps it. A recurrence copies it to every
  month it generates.
- `PlannedMovementsJob` (accounts-api, once a day at `PlannedMovements:RunAtUtc`, default 10:00 UTC) calls the account's actor
  (`RealizeDueMovementsCommand`), never the database: each movement becomes realized with the normal status event and a
  history entry with origin `system` and `originDetail: larito`, shown as "Assistente Pessoal: Lemi".
- Then two notices go to the Communications queue, to every member: `movements-auto-realized` (bell + e-mail) and
  `movements-due-soon` (e-mail, what falls in the next 3 days, ⏰ = schedule it, 🤖 = Lemi marks it). Idempotency keys carry the
  day and a digest of the movements, so replicas and re-runs do not repeat them. Types and templates (br/en/es) are seeded by the
  Communications migration `SeedPlannedMovementNotices`.
- `movements-auto-realized` also carries `<account_id>` and `<movement_ids>` (comma separated, in the order of `<list>`), so the
  bell can open each movement.

## Encrypted text columns

- Names, descriptions, history (diffs and the state before an edit), attachment file names, recurrence templates, custom category
  and subcategory names, account event subjects and chat messages are stored encrypted (AES-256-GCM, `enc:v1:` + nonce, tag and
  ciphertext). One key per column is derived (HKDF) from the data key and the column is the associated data, so a value cannot be
  moved to another column. Amounts, dates, ids and the links between rows stay in clear for the SQL aggregations.
- The data key is the ConfigVault secret `data-encryption-key` (`Encryption:DataKey`, base64, 32 bytes, **the same for accounts and
  chat**). Without it nothing is encrypted and the app works as before; an encrypted value without the key fails loudly.
  **Losing the key loses those texts: back the secret up before setting it.**
- Setting the key turns it on: new writes are encrypted and `EncryptionBackfillJob` encrypts what is already stored, in batches,
  idempotently (2 minutes after start, then hourly). Reads accept both formats during the transition.
- The values carry a version, so a rotation is: add `v2`, read both, re-encrypt in the background (not built yet).
- Searches on names (autocomplete, the list search) run in memory over the account's movements of the period.

