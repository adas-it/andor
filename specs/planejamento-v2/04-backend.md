# 04 · Backend (andor)

What the backend must do for Planning v2. The same text is in both repositories (`specs/planejamento-v2/04-backend.md`).
**The copy in andor wins**; when a phase changes it, copy it to kenobi in the same phase.

Status of the facts: the "today" statements were read in the code of `main` on 2026-12-28 (andor `172fe92`). They were **not** reproduced by
running the app. Confirm each one with a failing test before you fix it.

## 1. Modules and ownership

No new service. The modules that exist grow.

| Module | Owns after v2 | Calls (HTTP, bearer of the caller) |
|---|---|---|
| Accounts (`Src/Budget`) | Movements, transfers, budget areas | – |
| Assets (`Src/Assets`) | Assets of the family, **brokers** (an asset of type `Investment`), parts, holdings, trades, exchange rates | Accounts |
| Goals (`Src/Goals`) | **Projects** (`GoalKind.Project`) and the savings goals that exist today (`Save`, `PayOffDebt`) | Accounts, Assets |
| Tasks (`Src/Tasks`) | Tasks with cost, payments, repetition, money set aside, saved templates, **plan summary** | Accounts, Assets, Goals (the last two are new: add them to `AppHost.cs`) |
| Chat (`Src/Chat`) | Topics by subject | Accounts, Assets, Goals (the last two are new) |

Rules that hold everywhere:

- Seven projects per module; `DomainResult` → `ApplicationResult<T>` → `DefaultResponse<T>`; controllers extend `BaseController`.
- **Warn, do not block.** What is unusual but possible is saved and answered with an entry in `Warnings` of `DefaultResponse<T>`. Only data
  that makes no record possible fails (no name, no amount, no date, end before start).
- Contract changes are **additive** until phase 7. The mobile app and the kenobi version in production keep working: new input fields are
  optional and have a default.
- Money is `decimal(18,2)`; quantity and unit price of a holding are `decimal(18,8)`. Round to cents only the value.
- `today` comes from the client as the optional query `today=YYYY-MM-DD`, accepted when it is within one day of the UTC date; otherwise the
  UTC date is used. (Today every module uses UTC, so late at night a bill looks overdue one day early or late.)
- `AccountId` is in every query and every index. A child id (part, holding, task, note) is always loaded together with its `AccountId`.
- Assets, Goals and Tasks write through a service and a repository, without actors, unlike ADR-0002, and ADR-0012 does not list them.
  Keep the pattern each module has and protect it with a `RowVersion` (conflict → error 6099, 6199 or 6299, HTTP 400 with a clear message; the client
  reloads). See question Q-09.

## 2. Bugs to fix first (phase 0; B-06 in phase 1 and B-07 in phase 2b)

| Id | Today | Where | Expected | Example |
|---|---|---|---|---|
| B-01 | A contribution on the same day as the value date is added on top of the value | `Src/Budget/Andor.Accounts.Infrastructure/PlanningQueriesRepository.cs` (`m.Date >= valueDateStart`) | Count only `Date > ValueDate`: the typed value already includes that day | Value € 1,000 on 10 May, contribution € 200 on 10 May: € 1,000, today € 1,200 |
| B-02 | Editing the value of an asset without moving its date adds the old contributions again | kenobi `src/views/pages/assets/AssetDialog.tsx` and `Asset.Update` | Changing the value sets the value date to today, unless the person picks another date | Value € 1,000 on 1 May + € 200 in June = € 1,200. Person types 1,250: result € 1,250, today € 1,450 |
| B-03 | A withdrawal **adds** to the investment: `Value` is always positive and the direction is ignored | `PlanningQueriesRepository.cs` | A `MoneyDeposit` movement with role `Contribution` subtracts | € 1,000, withdraw € 100: € 900, today € 1,100 |
| B-04 | A movement created by a task has `AssetId` but no role, and no role counts as a contribution, so it is missing from "expenses this year" | `Src/Budget/Andor.Accounts.Application/Planning/PlanningSupportService.cs` (`CreateExpectedMovementFromTaskAsync`) | Task movements get role `Expense`, or `Contribution` when the asset is an `Investment`. Existing ones: see 9.1 | Tyres € 320 paid by a task: year expenses € 320, today € 0 |
| B-05 | The link dialog suggests `Acquisition` for every movement | kenobi `src/views/pages/assets/LinkMovementsDialog.tsx` | Suggest `Expense`; `Contribution` for investments | – |
| B-06 | Creating the planned movement can fail and nobody is told | `Src/Tasks/Andor.Tasks.Infrastructure/AccountsGateway.cs`, `TasksService.cs` | The task is saved, the answer has warning 6206 and `movementState: "missing"`; the screen offers "create again" | – |
| B-07 | Deleting an asset or goal leaves its id in movements, budget links, tasks and goals. `ClearAssetLinksAsync` and `ClearGoalLinksAsync` exist and nobody calls them | `PlanningSupportService.cs`, `AssetsService.DeleteAsync`, `GoalsService.DeleteAsync` | Deletion events (section 7) clean the references. Movements stay | – |
| B-08 | Budget links are refused when the split of a subcategory does not add up | `Src/Budget/Andor.Accounts.Domain/CategoryLinks/CategoryLink.cs` (`CategoryLinkDistributionMismatch`) | Saved, with the same code as a **warning** | Planned € 300, links € 200 + € 50: saved, warning "€ 50 without destination" |
| B-09 | Document kinds do not match: the API has `Insurance = 3, Invoice = 4`; kenobi sends `Invoice = 3, Policy = 4` | `Src/Assets/Andor.Assets.Domain/Asset.cs`, kenobi `src/types/app/planning.ts` | **The API wins.** kenobi changes to 3 = policy, 4 = invoice. The files already sent were tagged by kenobi, so their meaning is inverted: a one-off data migration swaps 3 and 4 in `AssetAttachments`. Release order in 9.2 | A PDF marked "Fatura" today is stored as 3; after the fix it is stored as 4 and still reads "Fatura" |
| B-10 | The same balance counts whole for two goals | `Src/Goals/Andor.Goals.Application/GoalsService.cs` | Keep the number, add warning 6106 "this money also counts for {goal}"; from phase 4 a goal can use a **part** | Savings € 1,000 funding two goals: both show € 1,000, now with the warning |
| B-11 | Assets, Goals and Tasks do nothing when an account is deleted (Chat erases its data) | the three modules; model to copy: `Src/Chat/Andor.Chat.Application/ChatDataEraser.cs` | They consume the same event and erase rows and files | – |
| B-12 | Goals turns failures of the other services into empty lists, so progress silently becomes 0 | `Src/Goals/Andor.Goals.Infrastructure/Gateways.cs` | Answer the goal with warning 6107 and `progressAvailable: false` | – |

Limits of today that stay as they are in v2: an installment purchase or a split movement links to one asset/goal at most as in the current movement dialog (Q-10).

## 3. Tasks

### 3.1 Entity `PlanningTask` (new fields)

| Field | Type | Default for existing rows | Meaning |
|---|---|---|---|
| `UnitAmount` | decimal? | `ExpectedAmount` | Price of one |
| `Quantity` | decimal(9,2) | 1 | – |
| `ExpectedAmount` | decimal? | unchanged | Kept in the contract; always `round(UnitAmount × Quantity, 2)`. An old client that sends only `ExpectedAmount` sets unit = amount, quantity = 1 |
| `Repeat` | enum None 0, Monthly 1, Yearly 2 | 0 | – |
| `RepeatUntil` | DateOnly? | null | Last possible date. Required for a repeating task of a project (default: end of the project) |
| `AnchorDay` | tinyint? | null | Day of the first due date. 31 Jan → 28 Feb → 31 Mar |
| `PreviousTaskId` | Guid? | null | The occurrence that created this one |
| `ResponsibleUserId` | Guid? | null | A member of the account |
| `PaidAmount`, `PaidOn`, `PaidByUserId` | decimal?, DateOnly?, Guid? | null | Set by `pay` |
| `PaidFromReserve` | decimal | 0 | What left the money set aside |
| `LinkedExistingMovement` | bool | false | The payment is a movement that existed before |

`AssetId`/`GoalId`: a new task has at most one. A row that has both today keeps both; the **goal** counts its cost and the asset only shows it.
`ExpectedSubCategoryId` and `DueDate` are required when `UnitAmount > 0`. A task without amount never creates a movement.

### 3.2 Rules

1. **Next occurrence.** `next(k)` = first due date + k months (or years), day = `min(AnchorDay, last day of the month)`.
   Only the open occurrence is a record. The later ones are a projection and are never stored.
2. **Pay** (`POST …/pay`): the planned movement becomes `Accomplished` with the paid amount, date and member. If `existingMovementId` comes, the
   planned movement is deleted, the existing one is linked (asset/goal, role `Expense`) and nothing is counted twice.
   Then `PaidFromReserve = min(money set aside, amount)`, and a repeating task creates its next occurrence, unless it passes `RepeatUntil` or the end of the project.
   Example: `Natação`, € 32 monthly, due 12 Jan 2027, paid: next one is due 12 Feb 2027.
3. **Undo** (`POST …/undo-payment`): the movement goes back to `Expected` (or, if it existed before, is unlinked and stays), the money returns
   to the reserve and the next occurrence is removed **only if it is untouched** (not paid, not edited). Otherwise it stays and warning 6207 says so.
4. **Match**: an accomplished expense not linked to anything, same subcategory, amount within 10% or € 1 (the larger), date within 15 days of the due date.
   The closest date wins, then the closest amount. `Clínica Patinhas € 42, 27 Dec` matches `Vacina anual € 42, 30 Dec`.
5. **Delete**: an open task takes its planned movement with it. A paid task also deletes the payment; the confirmation says it. The whole
   subject being deleted is different: see 7.
6. `complete` on a task with cost (old clients, board) = `pay` with the planned amount and today's date. `reopen` = `undo-payment`.
7. Editing the amount or date of an open task updates the planned movement; editing `PaidAmount`/`PaidOn` updates the paid movement.

### 3.3 Money set aside

`Reservation { Id, AccountId, SubjectType (1 asset, 2 project), SubjectId, Amount (+/−), Date, UserId, TaskId? }`.
`onAccount = max(0, Σ Amount)`. It never changes a balance. Withdrawing more than there is stores minus what there is and warns (6208).
Example: € 150 set aside, withdraw € 900 → € 0, not € −750.

### 3.4 Plan summary (the only source of the numbers of cards, detail, indicators and chart)

Input: open tasks with cost, payments, reservations, parts of brokers linked to the subject (Assets), start/end of projects (Goals), `today`.

- **Period**: asset = from today to the same day 12 months later, exclusive. Project = until its last day, inclusive. Project without an end = 12 months.
  Overdue occurrences count too: a monthly bill first due on 5 Nov 2026 counts 14 times on 28 Dec 2026 (2 overdue + 12).
- `toPay` = Σ of every occurrence in the period. `paid` = Σ `PaidAmount`. `total` (project) = `paid + toPay`.
- `saved = onAccount + Σ value of the linked parts` (converted to the account currency). `missing = max(0, toPay − saved)`.
- **Per month**: order the occurrences by date. For each due date `d`: `(accumulated until d − saved) / deposits(d)`, where `deposits(d)` is one today
  plus one on the same day of each following month that is ≤ `d`. The answer is the **largest** value, rounded **up** to the cent, and the due date that asked for it.
- **Status**, first that applies: no tasks → `empty`; nothing open → `done`; next one is overdue → `late`; next bill in ≤ 30 days and costs more than
  `saved` → `dueSoon`; `toPay > 0` and nothing missing → `covered`; nothing done and nothing saved → `planning`; else `inProgress`.

Worked example, car, today 28 Dec 2026, € 150 set aside:

| Due | Bill | Accumulated | Minus saved | Deposits | Per month |
|---|---|---|---|---|---|
| 10 Feb | 286.00 | 286.00 | 136.00 | 2 | 68.00 |
| 20 Mar | 52.40 | 338.40 | 188.40 | 3 | 62.80 |
| **15 Apr** | 190.00 | 528.40 | 378.40 | 4 | **94.60** |
| 12 May | 37.00 | 565.40 | 415.40 | 5 | 83.08 |
| 5 Oct | 320.00 (4 × 80) | 885.40 | 735.40 | 10 | 73.54 |

Result: to pay € 885.40, missing € 735.40, save **€ 94.60 per month** because of the bill of 15 April.
Other checks: swimming € 32 monthly = € 384 in 12 months; child € 679; trip € 48 paid of € 2,091, € 2,043 to pay.
The reference implementation is `prototype/src/modelo/plan.ts` with tests in `plan.test.ts` and `invest.test.ts` (kenobi). Port the tests to C#.

### 3.5 Endpoints (`v1/account/{accountId}`, service Tasks)

| Method and path | Body / answer | Permission |
|---|---|---|
| `GET tasks`, `GET tasks/{id}`, `PUT tasks/{id}/movement`, `POST tasks/{id}/complete\|reopen`, `GET tasks/usage` | as today; output gains the fields of 3.1 and `movementState` (`none`, `planned`, `paid`, `missing`) | as today |
| `POST tasks`, `PUT tasks/{id}` | as today + `unitAmount, quantity, repeat, repeatUntil, responsibleUserId`; on POST also `paid?: { amount, date, paidByUserId }` ("already paid") | budgets.edit |
| `POST tasks/batch` | `{ subjectType, subjectId, tasks: TaskInput[≤ 60] }`. All or nothing. Over the plan limit: 6203 with `remaining` | budgets.edit |
| `DELETE tasks/{id}` | 3.2 rule 5 | budgets.edit |
| `GET tasks/{id}/match` | `{ movementId, name, amount, date, userId } \| null` | budgets.view |
| `POST tasks/{id}/pay` | `{ amount, date, paidByUserId, existingMovementId? }` → `{ task, nextTask? }` | budgets.edit |
| `POST tasks/{id}/undo-payment` | → `{ task, removedNextTaskId? }` | budgets.edit |
| `POST tasks/{id}/movement/recreate` | after B-06 or a movement deleted elsewhere | budgets.edit |
| `GET plan/summaries?subjectType=&ids=&today=` | `PlanSummaryOutput[]` | budgets.view |
| `GET plan/calendar?months=12&today=` | `[{ month: "2027-02", assets: 340.40, projects: 1195.00 }]` | budgets.view |
| `POST plan/{subjectType}/{subjectId}/reservations` | `{ amount }` (negative = withdraw) → summary | budgets.edit |
| `GET/POST plan/templates`, `DELETE plan/templates/{id}` | templates the family saved: `{ name, kind, templateKey, color, tasks: [{ title, unitAmount, quantity, repeat, daysFromReference, subCategoryId }] }` | view / edit |

```jsonc
// PlanSummaryOutput
{ "subjectType": 1, "subjectId": "…", "periodEnd": "2027-12-28", "toPay": 885.40, "paid": 78.00, "total": 963.40,
  "saved": { "onAccount": 150.00, "linkedParts": 0.00 }, "missing": 735.40,
  "monthly": { "amount": 94.60, "deposits": 4, "dueDate": "2027-04-15", "taskId": "…", "needed": 528.40 },
  "tasksDone": 1, "tasksTotal": 6, "nextTaskId": "…", "nextBillId": "…", "status": "inProgress", "warnings": [] }
```

## 4. Assets of the family

- `AssetType` gains `Person = 6` and `Pet = 7`. They have no value and **do not enter the net worth**, the liquidity summary or the debt (Q-01).
  `CurrentValue` stays required in the database (0) and is not shown. No valuation is recorded for them.
- New columns in `Assets`: `TemplateKey` (≤ 30), `Color` (`#rrggbb`), `CoverScene` (tinyint, 0–3), `CoverBlobName?`, `Priority` (1–5, default 3), `IsFavorite`,
  `ResponsibleUserId?`, `Currency` (char 3, default: account currency), `DetailsJson` (list of `{ label ≤ 60, value ≤ 200 }`, at most 20), `RowVersion`.
- `AssetNote { Id, AssetId, AccountId, UserId, Date, Text ≤ 1000 }`. The `Notes` field of today stays and is shown as "description" in the sheet.
- Details, notes and cover of a child are personal data: encrypt `DetailsJson` and note text the way Accounts encrypts movement text
  (`Src/Budget/CLAUDE.md`, field encryption). Never log them.
- Endpoints: `POST`/`PUT assets` accept the new fields, optional. `PATCH assets/{id}/appearance` `{ color?, coverScene?, priority?, isFavorite?, responsibleUserId? }`.
  `PUT|GET|DELETE assets/{id}/cover` (JPEG, PNG or WebP, ≤ 2 MB, same storage as the attachments). `POST assets/{id}/notes`, `DELETE assets/{id}/notes/{noteId}`.
- Everything the detail does today (valuations, debt, attachments, AI extraction, linked movements) is unchanged.

The subcategory of each suggestion and the template keys are in `07-templates.md` (kenobi).

Template → type: `car`, `motorbike` → Vehicle; `house` → RealEstate; `child` → Person; `dog`, `cat` → Pet; `electronics`, `blank` → Other.

## 5. Projects (Goals)

- `GoalKind.Project` is the project of the prototype. New columns in `Goals`: `StartDate?`, `People?`, and the same appearance, details and notes as 4.
  `Deadline` is the end of the project. `TargetAmount` is the **budget** and may be 0 = "no limit" for this kind only.
- `Save` and `PayOffDebt` keep today's rules, contract and screen (progress, pace, monthly needed, simulator).
- For a project, `CurrentAmount`, `ProgressPercent` and pace come from the plan summary (`paid`), not from funding assets.
- From phase 4, a goal may be funded by **parts**: when at least one part of a broker points to the goal, only those parts count for that broker;
  while none does, the whole balance counts as today (B-10).
- Endpoints: `POST`/`PUT goals` accept the new fields; `PATCH goals/{id}/appearance`, cover and notes as in 4. `batch` output gains `startDate, deadline, color, coverScene`.
- Over the budget is a warning in the screen, never an error.

## 6. Investments

A **broker is an `Asset` of type `Investment`**. Its id does not change, so its movements, budget links and goals keep working.

### 6.1 Ledger of the broker

`BrokerEntry { Id, BrokerId, AccountId, Seq (increasing), Kind, Date, BrokerAmount (+/−, broker currency), AccountAmount?, MovementId?, UserId, CreatedAt, Allocations: [{ PartId, Amount }] }`,
`Kind`: Opening 1, TransferIn 2, TransferOut 3, Adjustment 4, LinkedContribution 5. Unique index on `MovementId` when not null.

- `balance = Σ BrokerAmount`. `unassigned = balance − Σ parts`; it may be negative and that is only a warning.
- **The ledger starts lazily.** While a broker has no entry, its balance is today's formula (`CurrentValue` + contributions after `ValueDate`, fixed by B-01 and B-03).
  The first write (transfer, balance update, part) stores `Opening = that balance`. No bulk data migration, no cross-service call in a migration.
- `ComputeEstimatedValue` returns the ledger balance once it exists. `RecordValuation` on a broker = `Adjustment` of the difference.
- A movement linked as `Contribution` by any client (role of today) becomes a `LinkedContribution` through the movement events (section 7), once per `MovementId`.

### 6.2 Transfers

In Accounts, `TransferKind` gains `InvestmentDeposit = 2` and `InvestmentWithdrawal = 3`.

- **Sign**: `CardCashAdvance` and `InvestmentWithdrawal` enter the account; `InvestmentDeposit` leaves it. Today every sum assumes "transfer = plus":
  fix `CashFlow.Transfers`, `DashboardQueries.BalanceBeforeAsync` and every other `MovementType.Transfer` sum (search all of them; add one signed property and use it).
- They need an active payment method that is not a credit card (default: the first one), accept no category, no lines and no recurrence, and no future date (Q-06).
- They are not income nor expense (`CountsInResult` stays false). In **budget areas**, the area with `IsSavings` adds `deposits − withdrawals` of the month to its actual.
  "Orçado x Realizado" per subcategory does not change.

Only Assets starts them: `POST brokers/{id}/transfers` → Assets calls Accounts `planning/transfers` with a client-generated `transferId` (idempotent) → stores the entry.
If Accounts fails, nothing is stored and the error goes back. If storing the entry fails, the next retry with the same `transferId` finds the movement and only stores the entry.

Example (account € 3,304.30; broker € 600; part "Reserva" € 300): deposit € 150, of which € 100 to "Reserva" →
account € 3,154.30, broker € 750, "Reserva" € 400, month expenses unchanged, budget area Investments +€ 150. Deleting it brings everything back.

**Checked transfer**: when an `Adjustment` has a larger `Seq` than the transfer, the balance was confirmed after it. Correcting it changes only the movement and the budget;
deleting it turns the entry into an `Adjustment` of the same amount with no `MovementId`. Broker and parts stay as they are.

**Withdrawal larger than the part**: the part goes to 0 and the rest comes from "without destination", with a warning. Part € 400, bring € 500: part € 0, unassigned −€ 100.

### 6.3 Parts

`BrokerPart { Id, BrokerId, AccountId, Name ≤ 80, Value, Purpose (reserve, future, trip, home, studies, car, other), Color, SubjectType?, SubjectId?, Targets: [{ ClassKey, Percent }] }`.

- Divide in proportion: € 750 over 400/200/100 → 428.57, 214.29, 107.14; the cents that are left go to the largest part, so the sum is exact.
- Targets may add up to anything: warning when ≠ 100.
- Deleting a part: its value goes back to "without destination", its holdings stay without a part.
- A part linked to an asset or project counts as `saved` in its plan summary.

### 6.4 Holdings and trades (phase 5)

`Holding { Id, BrokerId, AccountId, PartId?, Ticker ≤ 20, Name ≤ 120, ClassKey, Price, PriceDate, Trades: [{ Id, Kind Buy 1 / Sell 2, Date, Quantity, Price }] }`.
Classes (fixed keys): `stocks`, `safer-stocks`, `real-estate-funds`, `international`, `fixed-income`, `cash`, `crypto`.

- **Average price**: go through the trades by date (buys first on the same day). Buy: cost += qty × price. Sell: cost −= qty × average; the average does not change.
  Quantity 0 starts over. Selling more than there is: quantity 0, `oversold: true`, never an error.
  Examples: buy 2 at 9.60 and 1 at 10.20 → 3 units, average 9.80. Buy 5 at 49, 3 at 50.60, sell 2 at 51 → 6 units, average 49.60, value at 51.20 = 307.20.
- `value = quantity × (Price or average)`. Holdings **explain** the balance, they are never added to it. Holdings above the balance or the part: warning with "use this sum".
- **Want × have** of a part: base = `max(part value, Σ holdings)`; what is not invested counts as `cash`.
  "Reserva" € 400, target 80/15/5, holding € 307.20 of safer stocks → want 320/60/20, have 307.20/0/92.80; farthest class: fixed income, € 60 missing (`cash` is never the answer).
- Buying or selling does not change the balance of the broker. Prices are typed: no quote service (Q-05). Lareo never recommends an investment.

### 6.5 Exchange rate

`ExchangeRate { AccountId, Currency, UnitsPerAccountUnit decimal(18,6), Date }`, typed by the person. € 1 = R$ 6 → R$ 600 = € 100.
A transfer keeps both amounts as typed; the rate only suggests. A missing rate leaves the converted total out, with warning 6011; it never uses 1.
The currency of a broker cannot change after it is created.

### 6.6 Endpoints (`v1/account/{accountId}`, service Assets)

`GET brokers` (balance, unassigned, parts, counts, `ledgerStarted`), `GET brokers/{id}` (+ entries and holdings), `POST brokers`, `PUT brokers/{id}`, `DELETE brokers/{id}`,
`POST brokers/{id}/balance` `{ balance, scaleParts }`, `POST|PUT|DELETE brokers/{id}/transfers[/{transferId}]` `{ transferId, direction, accountAmount, brokerAmount, date, userId, paymentMethodId?, allocations }`,
`POST|PUT|DELETE brokers/{id}/parts[/{partId}]`, `PUT brokers/{id}/parts/values` (divide), `PUT brokers/{id}/parts/{partId}/targets`,
`POST|PUT|DELETE brokers/{id}/holdings[/{holdingId}]`, `POST|PUT|DELETE …/holdings/{holdingId}/trades[/{tradeId}]`, `GET|PUT exchange-rates`,
`POST brokers/{id}/merge` `{ sourceIds }` (9.4), `GET parts/by-subject?subjectType=&ids=` (used by Tasks and Goals).
GET needs budgets.view. Writes need budgets.edit; transfers need budgets.edit **and** transactions.create / edit / delete, checked by Accounts.

### 6.7 New endpoints of Accounts (`v1/account/{accountId}/planning`)

| Method and path | Use | Policy |
|---|---|---|
| `POST expected-movement` | as today + `assetRole`, `planningTaskId`, `paid?` | budgets.edit (as today) |
| `PUT expected-movement/{movementId}` | amount, date, name, subcategory | budgets.edit |
| `POST expected-movement/{movementId}/realize`, `/revert` | pay / undo | budgets.edit |
| `DELETE expected-movement/{movementId}` | task deleted | budgets.edit |
| `GET movement-match` | `amount, date, subCategoryId, kind` | transactions.view |
| `POST transfers`, `PUT transfers/{transferId}`, `DELETE transfers/{transferId}` | 6.2 | transactions.create / edit / delete |

`FinancialMovement` gains `PlanningTaskId?`; it goes in `FinancialMovementOutput` as `planningTaskId`, so the Movements screen can open the task.
These endpoints refuse a movement that does not belong to the account and one that has no `PlanningTaskId`/investment `TransferKind`.

## 7. Events

All through the Outbox, consumed with types owned by the consumer (ADR-0003, ADR-0006). Handlers are idempotent. Model to copy: `Src/Chat/Andor.Chat.Binder/AccountsEventsConsumer.cs`.

| Event | Publisher | Consumer and effect |
|---|---|---|
| `AssetDeletedEvent { AccountId, AssetId, UserId, OccurredOn }` | Assets, new topic `andor-assets-events` | Accounts: `ClearAssetLinksAsync`. Tasks: open tasks and their planned movements are deleted, paid ones stay as loose movements, reservations are removed. Goals: removes it from funding/about. Chat: topic read-only |
| `GoalDeletedEvent { … GoalId … }` | Goals, new topic `andor-goals-events` | Same, with `ClearGoalLinksAsync` |
| `AccountFinancialMovementAdded/Edited/RemovedDomainEvent` (exist) | Accounts | Tasks: an edited amount/date updates the task; a removed movement leaves the task open with `movementState: missing`. Assets: `LinkedContribution` entries; a removed transfer removes its entry (6.2 rule for a checked one) |
| Account deleted (exists; see `ChatAccountDeletedSubscriptionOptions`) | Accounts | Assets, Goals, Tasks erase the account (B-11) |

Loops: a consumer that changes its own row because of an event never calls Accounts back.
**Azure**: topics and subscriptions are created by hand before the deploy (as it was for Chat). List them in the PR description and in `BACKEND-PENDINGS.md`:
topics `andor-assets-events`, `andor-goals-events`; subscriptions `accounts-planning-cleanup`, `tasks-planning-cleanup`, `goals-assets-cleanup`, `chat-planning-subjects`,
`tasks-movement-changes`, `assets-movement-changes`, `assets-account-deleted`, `goals-account-deleted`, `tasks-account-deleted`.
Without configuration a consumer stays idle and logs a warning, as Chat does.

## 8. Chat by subject (phase 6)

- `ChatTopic` gains `SubjectType` (Movement 1, Asset 2, Project 3), `SubjectId`, `SubjectName?` (encrypted, written only when the subject is deleted), `SubjectDeletedAt?`, `ArchiveOfferDismissedAt?`.
  `MovementId` becomes nullable and stays in the contract. Unique index on `(AccountId, SubjectType, SubjectId)` for types 2 and 3 only: movement topics may be repeated today.
- Migration: existing topics get `SubjectType = 1`, `SubjectId = MovementId`. Nothing else changes for them.
- New: `GET subjects/{type}/{subjectId}` → topic or `data: null`; `POST subjects/{type}/{subjectId}/messages` creates the topic **with** the first message, in one write;
  `POST topics/{id}/dismiss-archive`. `ChatTopicListItemOutput` and `ChatTopicOutput` gain `subject: { type, id, name, color, coverScene, templateKey, deleted }`; `movement` stays.
- "Archive" in the screen = `resolve` of today. Writing in a resolved topic reopens it, for every type.
- Deleted subject: reading works, writing answers 17013.
- Names and covers are read from Assets/Goals when listing (only ids are stored), and the subject must belong to the account.
- Permissions as today: `chat.view`, `chat.write` (Owner, Editor **and Viewer** write). Limits as today: 2000 characters, 15 minutes to edit, 30 messages per minute.
- System lines, mentions, "Perguntar", linking a movement in "Geral", realtime and notifications stay. `chat.topic_opened` and `chat.topic_reply` carry the subject.

## 9. Data that exists today

Every migration is additive, has a test with rows of the old shape, and is checked by counting rows and summing amounts before and after. Never delete rows.

1. **Movements of tasks (B-04)**: movements with `OriginDetail = "Task"`, an `AssetId` and no role get role `Expense`. The ones of an investment stay without a role
   (they are contributions). Accounts does not know the type of the asset, so this is **not** a blind SQL update: a one-off job in the application layer asks Assets for the types. Jobs never use a repository directly.
2. **Document kinds (B-09)**: the EF migration swaps 3 ↔ 4 in `AssetAttachments`. Between the andor and the kenobi deploy (a few minutes) the labels look inverted and a new upload would be wrong. So: andor accepts
   an optional form field `kindVersion=2` in the upload; without it, 3 and 4 are swapped on arrival. kenobi sends `kindVersion=2`. The field goes away in phase 7.
3. **Assets**: `RealEstate`, `Vehicle`, `Business`, `Other` unchanged; `TemplateKey` by type (`house`, `car`, `blank`), scene 0, color by type, priority 3. "Other" can be changed to person or pet by editing.
4. **Investments → brokers**: same row, same id, everything "without destination". Several rows of the same broker may be joined with `merge`, only when the person asks:
   each source becomes a part of the target with its balance, its holdings move, and the source is **archived**, not deleted. The sum of balances before and after is the same.
5. **Goals**: `Project` → project with budget = `TargetAmount`, end = `Deadline`, start = creation date when empty. `Save`/`PayOffDebt` unchanged, in the list of Projects under the type filter.
6. **Tasks**: 3.1 defaults. A done task with a planned movement that never became real stays done and its movement stays planned: the screen shows the warning and offers "mark paid". Do not realize it silently.
7. **Chat**: section 8.

## 10. Permissions

| Action | Owner | Editor | Viewer |
|---|---|---|---|
| See assets, projects, investments, tasks | yes | yes | yes |
| Create, edit, delete, pay, set aside, transfer | yes | yes | **no** (403 with 6004 / 6104 / 6204) |
| Read and write chat | yes | yes | yes |
| Not a member | 403 in every endpoint, also for ids that exist |

The planning modules check `planning-access` in each service method, as today; Accounts checks its own policies. Follow the three pillars of `.github/skills/pre-commit-code-review/SKILL.md`.

## 11. Plan limits

Assets count for `AssetsMax` (a broker is one asset; parts and holdings do not count). Goals and projects share `GoalsMax`. Open tasks count for `TasksMax`; future occurrences do not.
A template never enters half: `tasks/batch` fails as a whole with 6203 and `remaining`. The screen checks `usage` before the last step.
Today: free 3/2/10, middle 15/10/50, top unlimited (`Src/Subscriptions/Andor.Subscriptions.Infrastructure/Config/SeedData.cs`). See Q-07: a trip template has 8 tasks selected.

## 12. New error and warning codes

| Code | Kind | Meaning |
|---|---|---|
| 6009 | error | Invalid broker, part, holding or trade |
| 6010 | warning | Parts add up to more than the balance |
| 6011 | warning | No exchange rate for the currency |
| 6012 | warning | Transfer took more than the part had |
| 6099, 6199, 6299 | error | Changed by someone else: reload |
| 6106 | warning | The same money counts for another goal |
| 6107 | warning | Progress not available now |
| 6206 | warning | Task saved, movement not created |
| 6207 | warning | Next occurrence kept because it was changed |
| 6208 | warning | Withdrew only what there was |
| 17013 | error | Conversation of a deleted subject: read only |

Check that the numbers are still free before using them. Messages of the API stay in English; kenobi maps the code to the text of the three languages.

## 13. Backend tests

Projects: `Tests/Assets/Andor.Assets.ComponentTests`, `Tests/Goals/Andor.Goals.ComponentTests`, `Tests/Tasks/Andor.Tasks.ComponentTests`, `Tests/Chat/Andor.Chat.ComponentTests`,
`Tests/Budget/Andor.Accounts.{Domain.Tests,Infrastructure.Tests,ComponentTests}`. For each phase: domain rules with the numbers of this document; API tests for Owner, Editor, Viewer and a
stranger; another account's id; migration from the old shape; each consumer receiving the same event twice; Accounts unavailable.
