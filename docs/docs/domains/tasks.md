# Tasks & Planning Domain

## Description

The **Tasks** bounded context (`Andor.Tasks.*`, folder `Src/Tasks`, service `tasks-service`) owns
**financial tasks**, **recurring obligations**, **planned cash-flow reservations**, **12-month
planning calendars**, and **reusable plan templates** for an account's personal assets and
projects/goals.

Tasks bridge **future planning** and **actual cash flow**: when a task has an expected cost, it can
create a planned movement in [Budget (`accounts-api`)](budget.md), match against an existing
movement, or record payment directly (creating/marking the movement paid and automatically
spawning the next occurrence when recurring).

| Fact | Value |
|---|---|
| Deployable service | `tasks-service` (`Andor.Tasks.Service`) |
| Public route prefix (reverse proxy) | `/tasks/*` → forwarded with `/tasks` stripped |
| Controller base routes | `v1/account/{accountId}/tasks`, `v1/account/{accountId}/plan` |
| DB schema | `Tasks` (`TasksDbContext`) |
| Synchronous HTTP dependency | `accounts-api` (membership/permission checks, creating/updating/matching/undoing movements) |
| Integration topic consumed | `andor-accounts-events` (`AccountsEventsConsumer` — reacts to movement deletions/changes and account removals) |

## Domain model

### `PlanningTask` — aggregate root

| Field | Notes |
|---|---|
| `Id`, `AccountId` | Task identifier scoped to a Budget account. |
| `Title`, `Note` | Task title and optional free-text note. |
| `DueDate`, `DoneAt` | Due date and completion timestamp. Tasks are grouped into `TaskBucket` (`Overdue`, `Next30Days`, `Later`, `Done`). |
| `AssetId`, `GoalId` | Optional links to an [Asset](personal-assets.md) or [Goal / Project](goals.md). |
| `UnitAmount`, `Quantity`, `ExpectedAmount` | Cost breakdown (`HasCost` when `ExpectedAmount > 0`). |
| `ExpectedSubCategoryId`, `ExpectedPaymentMethodId`, `ExpectedMovementId` | Budget movement metadata and link to the synchronized movement in `accounts-api`. |
| `MovementState` | Computed: `"none"` (no cost), `"missing"` (has cost but no linked movement), `"planned"` (linked, unpaid), `"paid"` (paid/settled). |
| `Repeat`, `RepeatUntil`, `AnchorDay`, `PreviousTaskId` | Recurrence schedule (`None`, `Monthly`, `Yearly`), anchoring the day of month across occurrences. |
| `ResponsibleUserId` | Optional account member assigned to the task. |
| `ReminderDaysBefore`, `ReminderTime`, `ReminderTimeZone`, `ReminderText`, `ReminderUserId`, `RemindAtUtc` | Optional reminder: when (local time and IANA zone), the text (empty = the title), who turned it on, and the next instant to send. |
| `PaidAmount`, `PaidOn`, `PaidByUserId`, `PaidFromReserve`, `LinkedExistingMovement` | Settlement audit details when paid or matched to an existing movement. |
| `RowVersion` | Optimistic concurrency token. |

### Reminders

`TaskRemindersJob` runs every minute and asks Communications (queue `request-notification`, type `task-reminder`) to send
what is due, by push and in the bell. It goes to the responsible person or, without one, to who turned the reminder on.
A repeating task is reminded in every period, completed or not; completing it creates the next occurrence with the same
reminder. A moment that has passed is never sent late when a task is saved. The idempotency key is the task and the
instant, so a repeated run sends nothing twice. When a member leaves the account
(`AccountMemberRemovedDomainEvent`), their tasks lose the responsible person and they receive no more reminders.

Configuration: `ServiceBus` (with the queue `request-notification`; the credential needs Send on it). The subscription
`tasks-account-deleted` must let `AccountMemberRemovedDomainEvent` through if it has a filter.

### Supporting planning entities (`PlanController`)

- **`PlanReservation`** — money explicitly reserved toward a `PlanSubjectType` (`Asset = 1`, `Project = 2`), capped against remaining planned cost.
- **`PlanSummaryCalculator`** — aggregates planned costs, paid totals, reserves, and overdue/upcoming counts per Asset or Project.
- **`PlanTemplate`** — reusable checklist of tasks that can be instantiated in batch (`POST /tasks/batch`) when starting a new project or onboarding a new asset.

## Endpoints

All endpoints require Bearer JWT (`[Authorize]`) and verify account membership/permissions against `accounts-api`.

### Tasks (`v1/account/{accountId}/tasks`)

| Method | Route | Description |
|---|---|---|
| `GET` | `/tasks` | Lists tasks grouped into buckets (`TasksSummaryOutput`). Filters: `status`, `assetId`, `goalId`, `today`. |
| `GET` | `/tasks/{taskId}` | Retrieves a single task (`PlanningTaskOutput`). |
| `POST` | `/tasks` | Creates a task; if it has an expected cost and budget metadata, creates the corresponding planned movement in `accounts-api`. |
| `POST` | `/tasks/batch` | Creates multiple tasks at once (e.g. from a `PlanTemplate`). |
| `PUT` | `/tasks/{taskId}` | Updates task fields and synchronizes changes to the linked planned movement. |
| `PUT` | `/tasks/{taskId}/movement` | Links or unlinks (`movementId = null`) an existing Budget movement without completing the task. |
| `GET` | `/tasks/{taskId}/match` | Searches `accounts-api` for candidate movements that match the task's amount/date/category. |
| `POST` | `/tasks/{taskId}/pay` | Marks the task as paid, settles or creates the Budget movement, optionally applies reserves, and generates the next occurrence if recurring. |
| `POST` | `/tasks/{taskId}/undo-payment` | Reverts payment on the task and its linked movement (preserving a next occurrence if already modified, returning `NextOccurrenceKept`). |
| `POST` | `/tasks/{taskId}/movement/recreate` | Re-creates a missing planned movement in `accounts-api` (`MovementState == "missing"`). |
| `POST` | `/tasks/{taskId}/complete` | Marks a non-cost (or manually settled) task as done. |
| `POST` | `/tasks/{taskId}/reopen` | Reopens a completed task. |
| `DELETE` | `/tasks/{taskId}` | Deletes the task. |
| `GET` | `/tasks/usage` | Returns task counts for plan entitlement enforcement. |

### Planning summaries, calendar & templates (`v1/account/{accountId}/plan`)

| Method | Route | Description |
|---|---|---|
| `GET` | `/plan/summaries` | Batch financial plan summaries per `subjectType` (`Asset` / `Project`) and comma-separated `ids`. |
| `GET` | `/plan/calendar` | 12-month (configurable `months`) forward cash-flow calendar of upcoming task obligations. |
| `POST` | `/plan/{subjectType}/{subjectId}/reservations` | Adds a reserve allocation toward an Asset or Project plan. |
| `GET` / `POST` / `DELETE` | `/plan/templates` (`/{templateId}`) | Lists, creates, or deletes custom `PlanTemplate`s for the account. |

## Domain error codes (`TaskErrorCode`)

| Code | Name | Meaning |
|---|---|---|
| `6201` | `InvalidTitle` | Task title is empty or exceeds max length. |
| `6202` | `InvalidExpectedMovement` | Invalid cost, quantity, or movement linkage parameters. |
| `6203` | `PlanLimitReached` | Account's subscription entitlement limit for tasks was reached. |
| `6204` | `NotFound` | Task or template not found in this account (`404`). |
| `6205` | `Forbidden` | Caller lacks permission on the target account (`403`). |
| `6206` | `MovementNotCreated` | Task was saved, but creating the planned movement in `accounts-api` failed. |
| `6207` | `NextOccurrenceKept` | Payment was undone, but the auto-generated next recurring task was already modified and kept. |
| `6208` | `ReservationCapped` | Reservation amount was capped at the remaining planned balance. |
| `6209` | `InvalidReminder` | Reminder without due date, with an unknown time zone, out of range or with a text over 200 characters. |
| `6210` | `ResponsibleNotMember` | The responsible person is not a member of the account. |
| `6299` | `ConcurrencyConflict` | Optimistic concurrency mismatch (`RowVersion`). |

## Integration with other services

```mermaid
sequenceDiagram
    autonumber
    participant UI as Web App (Kenobi)
    participant TSK as tasks-service
    participant ACC as accounts-api
    participant SB as Azure Service Bus<br/>(andor-accounts-events)

    UI->>TSK: POST /tasks/{taskId}/pay { amount, date, paymentMethodId }
    TSK->>ACC: verify membership & create/settle FinancialMovement
    ACC-->>TSK: movementId
    TSK->>TSK: mark task paid + spawn next occurrence (if Repeat != None)
    TSK-->>UI: PayTaskOutput { task, nextTask }

    Note over ACC,TSK: If a linked movement is later deleted directly in Budget:
    ACC->>SB: MovementDeleted event
    SB->>TSK: AccountsEventsConsumer clears ExpectedMovementId → MovementState = "missing"
```
