# Goals & Projects Domain

## Description

The **Goals** bounded context (`Andor.Goals.*`, folder `Src/Goals`, service `goals-service`) lets
account members define and track **financial goals and multi-step projects** — savings targets
("emergency fund"), debt payoff plans ("pay off mortgage"), and structured life projects ("trip to
Japan", "home renovation") — with live progress computed from linked [Assets](personal-assets.md)
and [Budget](budget.md) movements.

| Fact | Value |
|---|---|
| Deployable service | `goals-service` (`Andor.Goals.Service`) |
| Public route prefix (reverse proxy) | `/goals/*` → forwarded with `/goals` stripped |
| Controller base route | `v1/account/{accountId}/goals` |
| DB schema | `Goals` (`GoalsDbContext`) |
| Synchronous HTTP dependencies | `accounts-api` (membership/permissions & movement totals), `assets-service` (funding asset values) |
| Integration topic consumed | `andor-accounts-events` (`AccountsEventsConsumer`) |

## Domain model

### `Goal` — aggregate root

| Field | Notes |
|---|---|
| `Id`, `AccountId` | Scoped to a Budget account. |
| `Name`, `Notes`, `Details` | Goal title, free-text notes, and structured key/value `GoalDetailField` pairs. |
| `Kind` (`GoalKind`) | `Save = 1`, `PayOffDebt = 2`, `Project = 3`. |
| `TargetAmount` | Financial target amount. |
| `StartDate`, `Deadline` | Optional start and target completion dates. |
| `People`, `TemplateKey` | Optional participant count and template identifier (used for projects). |
| `AboutAssetId` | Optional reference to an [Asset](personal-assets.md) that the goal is about (e.g. a house or car). |
| `FundingAssets` (`GoalFunding[]`) | Collection of funding asset IDs from `assets-service` whose balances contribute toward the goal's progress. |
| `Color`, `CoverScene`, `HasCover`, `IsFavorite`, `ResponsibleUserId` | Visual appearance, custom cover photo (max 2 MiB, JPEG/PNG/WebP), and member assignment. |
| `PaceStatus` (`GoalPaceStatus`) | Computed progress status: `OnTrack = 1`, `Almost = 2`, `Behind = 3`, `Completed = 4`. |
| `NotesList` (`GoalNote[]`) | Dated journal entries authored by account members. |

## Endpoints

All endpoints require Bearer JWT (`[Authorize]`) and validate account permissions with `accounts-api`.

| Method | Route | Description |
|---|---|---|
| `GET` | `/v1/account/{accountId}/goals` | Lists goals with summary & computed pace (`GoalsSummaryOutput`). Query: `includeCompleted` (default `true`). |
| `GET` | `/v1/account/{accountId}/goals/{goalId}` | Detailed goal view (`GoalDetailOutput`), including notes, funding assets, and progress breakdown. |
| `POST` | `/v1/account/{accountId}/goals` | Creates a goal or project (`CreateGoalRequest`). |
| `PUT` | `/v1/account/{accountId}/goals/{goalId}` | Updates goal details (`UpdateGoalRequest`). |
| `PATCH` | `/v1/account/{accountId}/goals/{goalId}/appearance` | Updates color, cover scene, favorite flag, or responsible user. |
| `PUT` / `GET` / `DELETE` | `/v1/account/{accountId}/goals/{goalId}/cover` | Uploads (`multipart/form-data`, ≤ 2 MiB), streams (binary), or deletes the custom cover photo. |
| `POST` / `DELETE` | `/v1/account/{accountId}/goals/{goalId}/notes` (`/{noteId}`) | Adds or removes a dated note on the goal. |
| `POST` | `/v1/account/{accountId}/goals/{goalId}/complete` | Marks the goal as completed. |
| `POST` | `/v1/account/{accountId}/goals/{goalId}/reopen` | Reopens a completed goal. |
| `DELETE` | `/v1/account/{accountId}/goals/{goalId}` | Deletes the goal. |
| `POST` | `/v1/account/{accountId}/goals/batch` | Batch lookup of goal titles/metadata by IDs (used by UI and planning cross-references). |
| `GET` | `/v1/account/{accountId}/goals/usage` | Returns active goal count for subscription entitlement checks. |

## Domain error codes (`GoalErrorCode`)

| Code | Name | Meaning |
|---|---|---|
| `6101` | `InvalidName` | Name is empty or invalid. |
| `6102` | `InvalidTargetAmount` | Target amount is non-positive or invalid. |
| `6103` | `PlanLimitReached` | Account's subscription entitlement limit for goals was reached. |
| `6104` | `NotFound` | Goal not found (`404`). |
| `6105` | `Forbidden` | Caller lacks permission on the account (`403`). |
| `6106` | `SharedFundingAsset` | Funding asset conflict across goals. |
| `6107` | `ProgressUnavailable` | Downstream `assets-service` or `accounts-api` could not supply progress data. |
| `6108`–`6112`, `6117`–`6118` | Validation codes | Invalid color hex, cover scene, priority, detail fields, note text, dates, or people count. |
| `6113`, `6115` | `NoteNotFound`, `CoverNotFound` | Note or cover photo not found (`404`). |
| `6114` | `InvalidCover` | Cover image missing, too large, or unsupported MIME type. |
| `6116` | `ConcurrencyConflict` | Optimistic concurrency mismatch (`409`). |

## Integration with other services

```mermaid
flowchart LR
    UI["Kenobi Web SPA"] -->|"HTTPS via YARP (/goals)"| GOL["goals-service"]
    GOL -->|"HTTP: membership, permissions,<br/>linked movements"| ACC["accounts-api"]
    GOL -->|"HTTP: funding asset balances<br/>& asset metadata"| AST["assets-service"]
    SB[("Azure Service Bus<br/>andor-accounts-events")] -->|"AccountsEventsConsumer"| GOL
    UI -.->|"GET /tasks + /plan/summaries<br/>(filtered by goalId)"| TSK["tasks-service"]
```

- **Goals → Accounts**: Verifies caller permissions and reads linked movement totals.
- **Goals → Assets**: Reads current balances of `FundingAssets` and metadata for `AboutAssetId` so
  goal progress reflects real holdings and valuations without duplicating asset state.
- **Accounts → Goals (`andor-accounts-events`)**: `AccountsEventsConsumer` reacts asynchronously to
  account-level lifecycle events.
- **Tasks ↔ Goals**: Financial tasks in [Tasks](tasks.md) reference `GoalId` so project budgets,
  reserves, and checklists aggregate cleanly per project.
