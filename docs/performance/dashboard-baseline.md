# Dashboard performance baseline (F1)

Measured on 2026-12-06 on `perf/dashboard-baseline` from `main` 8220dde, with no production code changed. This covers `GET v1/account/{accountId}/dashboard?year&month&upcomingDays`: `DashboardController` → `DashboardService.GetAsync` → `DashboardQueries`, plus `IAccountQueriesRepository.GetByIdAsync`, `IHistoryWindowService`, `IBudgetVsActualService.YearAsync`, `IMovementOutputBuilder` and `IMovementAttachmentsReader`.

**Summary.** The main cost of the endpoint is not the movements. It is loading the `Account` aggregate. `GetByIdAsync` loads the account and its six auto-included collections as one SQL statement. That statement returns the cartesian product of the account's categories, subcategories, payment methods, members and invites: 18,560 rows (11.8 MB) for an ordinary account and 266,760 rows (166 MB) for a slightly richer one. It takes 70–98% of the request time. A one-line change (`AsSplitQuery`) brings that load down to about 2 ms and 18–25 KB. Every other account-scoped endpoint pays the same cost, because they all call `GetByIdAsync`. Movement volume is the second factor. It matters mostly when the user views a past month. Encryption plays no part: the Budget module does not encrypt anything.

## 1. Environment

| Item | Value |
|---|---|
| Machine | Intel i7-12850HX (24 logical processors), 32 GB RAM, Windows 11 Pro 10.0.26300 |
| Runtime | .NET SDK 10.0.404, Release build, workstation GC |
| Data access | EF Core 10.0.15 (`Microsoft.EntityFrameworkCore.SqlServer`) |
| Database | SQL Server LocalDB 17.0.5045.3 (SQL Server 2025 engine), throwaway catalog `AndorDashboardBench`, shared-memory connection on the same machine |
| Host | The real `Andor.Accounts.Service` in process, through `WebApplicationFactory` (`ComponentTestWebApplicationFactory`). DI wiring, middleware, authorization and JSON options are the real ones. Only the `AccountsContext` connection is replaced, and the benchmark lowers logging to Warning. |

LocalDB on the same machine has almost no network cost. The SQL bytes column below is how this result carries over to Azure SQL (see section 6).

## 2. Method

The benchmark is in `Tests/Budget/Andor.Accounts.Benchmarks`. It is a console app and is not in the CI matrix. It runs against LocalDB only: `BenchDatabase.Guard()` refuses any other data source or catalog, and the app clears `ConnectionStrings__*`, `ConfigVault__*` and `Tenants__*` from its environment before starting.

```
dotnet run -c Release --project Tests/Budget/Andor.Accounts.Benchmarks -- --sizes 50,200,600,200r --months 24
```

Options:

| Option | Default | Effect |
|---|---|---|
| `--iterations` | 30 | Number of timed requests |
| `--warmup` | 5 | Number of warm-up requests before timing |
| `--out <dir>` | `%TEMP%\andor-dashboard-bench\<timestamp>` | Output folder |
| `--keep-db` | off | Keeps the database instead of dropping it at the end |

Each size runs in its own child process: one process seeds, a new one measures. The database is dropped at the end unless `--keep-db` is given. A full run of the four sizes took about 25 minutes.

**Seeding.** The account is created through the real endpoints. Movements are created with the domain factory (`FinancialMovement.Create`) and saved in batches through `AccountsContext`.

- Account: BRL, the default seeded classification, three debit accounts or Pix, and three credit cards with different closing and due days. A partner is invited and accepts as Editor.
- Each of the 24 months, plus 2 future months of planned items:
  - about 5% income;
  - 45% card purchases;
  - the rest debit, Pix and boleto, with 8% split into 2–3 lines;
  - 3% deleted and 3% planned;
  - one invoice payment per card invoice.
- Annual budgets for the previous and the current year, with 25 subcategories.
- The plan is unlimited, so the history window does not cut anything off.

**Sizes.** `50`, `200` and `600` are movements per month. `200r` ("rich") has the same 200 movements per month on a slightly bigger account: 5 custom categories × 4 subcategories, 3 more payment methods, a third member (Viewer) and 2 pending invites. Section 4 explains why this variant matters.

**What is timed.**

- Requests: one cold request, after `CHECKPOINT; DBCC DROPCLEANBUFFERS; DBCC FREEPROCCACHE` in a fresh process. Then 5 warm-up requests and 30 timed requests for the **current month**, and 15 timed requests for the **month 12 months ago**. Tables show the median / p95 (nearest rank).
- Stages: each application port the endpoint uses is wrapped by a timing `DispatchProxy`, so each stage is timed inclusively and nested calls keep their path.
  - "GetAsync exclusive" is `DashboardService.GetAsync` minus its children, which is the in-memory computation plus the mapping to the DTO.
  - "Framework residual" is HTTP minus the pipeline's work. It covers routing, authorization CPU, JSON writing and TestServer.
- Queries: a `DbCommandInterceptor` records each SQL command:
  - exec = time until the first result;
  - total = time until the reader is disposed, so it includes reading and materialization;
  - rows = `DbDataReader` read count.
- Plans: the current-month request runs again with `SET STATISTICS XML, IO ON`. Each statement's actual plan is saved as `plans-<size>/Qxx.sqlplan`. A separate run, without the plan XML, records TDS bytes received per statement (`SqlConnection.RetrieveStatistics`).
- Serialization: the response DTO is serialized with the app's MVC `JsonOptions` (median of 200 runs). Payload size is the HTTP body length.
- Experiments: the `Account` load runs alone, with fresh contexts, in three variants (section 5).

Each run writes `summary.md`, `results-<size>.md`, `queries-<size>.sql` and the plans.

## 3. Dataset sizes

| Size | Movements | Deleted / planned | Card purchases | Split movements (lines) | Account aggregate: categories / subcategories / payment methods / members / invites | Seed time |
|---|---|---|---|---|---|---|
| 50 | 1,224 | 24 / 73 | 480 | 46 (115) | 10 / 58 / 16 / 2 / 1 | 8 s |
| 200 | 4,901 | 123 / 273 | 2,016 | 198 (487) | 10 / 58 / 16 / 2 / 1 | 10 s |
| 600 | 14,701 | 462 / 823 | 6,120 | 593 (1,476) | 10 / 58 / 16 / 2 / 1 | 14 s |
| 200r | 4,901 | 123 / 273 | 2,016 | 198 (487) | 15 / 78 / 19 / 3 / 4 | 54 s |

The biggest dataset is 600 per month, about 14,700 rows. It was kept at that size because memory on the machine is limited. It is already far above what a family records: 600 per month is about 20 movements a day.

## 4. Results

### Headline (ms, median / p95, warm unless noted)

| Size | Cold | Current month HTTP | `GetByIdAsync` | In-memory + mapping | DB total ¹ | Queries | Rows read | SQL bytes received | Body bytes | Month 12 months ago HTTP |
|---|---|---|---|---|---|---|---|---|---|---|
| 50 | 1,936 | 299 / 368 | 274 / 350 | 0.4 / 1.3 | 299 / 368 | 19 | 19,267 | 11.6 MiB | 28,472 | 302 / 359 |
| 200 | 1,934 | 372 / 437 | 311 / 354 | 1.0 / 2.1 | 385 / 444 | 19 | 20,431 | 11.9 MiB | 67,341 | 449 / 536 |
| 600 | 2,079 | 422 / 489 | 294 / 334 | 1.2 / 3.0 | 459 / 533 | 19 | 22,635 | 12.6 MiB | 136,586 | 628 / 788 |
| 200r | 6,538 | 3,570 / 4,483 | 3,512 / 4,416 | 0.7 / 1.3 | 3,579 / 4,499 | 19.3 | 268,823 | 166.1 MiB | 69,814 | 3,587 / 4,364 |

¹ The sum of each command's span, from execute until the reader is disposed. Split-query commands run while the reader of the previous statement is still open, so their spans overlap. That is why the sum can be larger than the HTTP time.

Other measurements:

- **JSON serialization** of the response takes 0.1–0.3 ms median and at most 0.7 ms p95, at every size.
- **Framework residual** is 1.4–2.0 ms.
- **Cold requests** run 22 queries, because the plan and entitlement lookups are cached afterwards. The DB part of a cold request is 1,018 / 1,017 / 1,309 / 5,660 ms for the four sizes.

### Stages, per size

These are inclusive times of the direct children of `DashboardService.GetAsync`, in ms, median / p95.

| Stage | 50 current | 50 past | 200 current | 200 past | 600 current | 600 past | 200r current | 200r past |
|---|---|---|---|---|---|---|---|---|
| `IAccountQueriesRepository.GetByIdAsync` | 274 / 350 | 257 / 319 | 311 / 354 | 326 / 427 | 294 / 334 | 300 / 417 | 3,512 / 4,416 | 3,465 / 4,223 |
| `IDashboardQueries.BetweenAsync` | 4.8 / 6.5 | 20 ² | 20.8 / 36.0 | 62.5 / 83.9 | 46.6 / 66.6 | 203 / 245 | 15.2 / 21.1 | 56.4 / 80.2 |
| `IDashboardQueries.InvoicePurchasesAsync` | 3.2 / 4.3 | 11 ² | 14.4 / 19.3 | 34.8 / 41.3 | 29.0 / 36.7 | 92.5 / 120 | 11.8 / 15.3 | 32.2 / 48.5 |
| `IDashboardQueries.InvoicePaymentsAsync` | 1.5 / 1.8 | – | 1.7 / 2.5 | 2.4 / 14.1 | 1.7 / 5.7 | 2.6 / 3.0 | 1.4 / 3.7 | 2.2 / 10.6 |
| `IDashboardQueries.StatementsAsync` | 0.4 / 0.6 | – | 0.5 / 0.8 | 0.5 / 0.8 | 0.5 / 2.2 | 0.5 / 0.9 | 0.5 / 0.9 | 0.5 / 1.5 |
| `IDashboardQueries.BalanceBeforeAsync` (×2) | 2.3 / 3.3 | – | 5.0 / 6.6 | 4.4 / 5.8 | 10.7 / 11.7 | 8.4 / 11.6 | 4.3 / 5.5 | 3.9 / 5.1 |
| `IBudgetVsActualService.YearAsync` | 3.9 / 12.8 | – | 8.6 / 18.0 | 7.5 / 11.1 | 11.9 / 29.1 | 10.7 / 19.9 | 7.1 / 12.1 | 7.1 / 14.4 |
| `IDashboardQueries.RecentAsync` | 2.8 / 4.0 | – | 8.5 / 12.3 | 8.1 / 16.0 | 21.4 / 30.6 | 17.9 / 31.9 | 6.8 / 9.0 | 6.6 / 8.2 |
| `IMemberPermissions.HasAsync` | 0.4 / 1.1 | – | 0.6 / 1.2 | 0.5 / 2.1 | 0.6 / 1.7 | 0.6 / 0.9 | 0.5 / 0.8 | 0.5 / 0.7 |
| `IMovementAttachmentsReader` + `IMovementOutputBuilder` | 1.0 / 1.5 | – | 1.3 / 1.9 | 1.2 / 2.2 | 1.3 / 2.1 | 1.3 / 1.7 | 1.1 / 2.0 | 0.9 / 1.3 |
| `IHistoryWindowService.ForBillingOwnerAsync` (cached) | 0.0 | 0.0 | 0.0 | 0.0 | 0.0 | 0.0 / 1.6 | 0.0 / 1.2 | 0.0 / 0.8 |
| In-memory computation + DTO mapping (exclusive) | 0.4 / 1.3 | 0.5 / 0.7 | 1.0 / 2.1 | 1.1 / 4.6 | 1.2 / 3.0 | 2.5 / 3.3 | 0.7 / 1.3 | 1.0 / 5.5 |
| **HTTP total** | **299 / 368** | **302 / 359** | **372 / 437** | **449 / 536** | **422 / 489** | **628 / 788** | **3,570 / 4,483** | **3,587 / 4,364** |

² At size 50, the past-month stage times were not extracted separately. The values shown are the sum of the stage's two SQL statements from the query tables below. "–" means about the same as the current month.

### Queries, per size

Notes for these tables:

- Q numbers follow the order of execution in a current-month request. Statement text is in `queries-<size>.sql` in the run output.
- "total" is median / p95 in ms, from execute until the reader is disposed.
- "rows" is the reader's read count.
  - EF reads the follow-up statements of a split query (Q04, Q06, Q08, Q16) through the main reader's command, so their read count shows 0. "plan rows" gives the actual rows from the execution plan.
  - Q10 reports 6 reads for 2 rows because aggregates go through extra result sets.
- "KB" is the TDS bytes received for the statement.
- "past" is the request for the month 12 months ago.

**50 movements per month**

| Id | Issued by | Total | Rows | Plan rows | KB | Past total | Past rows |
|---|---|---|---|---|---|---|---|
| Q02 | `GetByIdAsync` (account aggregate) | 273 / 350 | 18,561 | 18,560 | 11,786 | 257 / 319 | 18,561 |
| Q03 | `BetweenAsync` movements | 4.4 / 6.1 | 173 | 172 | 62 | 12.9 / 22.7 | 728 |
| Q04 | `BetweenAsync` split lines | 2.6 / 3.6 | 0 | 5 | 1 | 7.4 / 14.3 | – |
| Q05 | `InvoicePurchasesAsync` movements | 2.8 / 4.0 | 70 | 69 | 27 | 8.1 / 22.4 | 304 |
| Q06 | `InvoicePurchasesAsync` split lines | 1.2 / 2.6 | 0 | 0 | 0 | 3.2 / 7.2 | – |
| Q07 | `InvoicePaymentsAsync` | 1.3 / 1.6 | 11 | 10 | 4 | 1.7 / 2.1 | 47 |
| Q10 | `BalanceBeforeAsync` (×2) | 2.0 / 2.9 | 6 | 2 | 0 | 1.8 / 3.1 | 6 |
| Q12 | `ICommandsAnnualBudgetRepository.GetAsync` | 0.4 / 0.8 | 26 | 25 | 5 | 0.4 | 26 |
| Q13 | `ByMonthAsync` (single-line movements) | 1.3 / 1.8 | 361 | 360 | 10 | 1.4 / 3.3 | 367 |
| Q14 | `ByMonthAsync` (split lines) | 1.2 / 1.6 | 46 | 45 | 1 | 1.3 / 2.0 | 62 |
| Q15 | `RecentAsync` top 5 | 2.7 / 3.8 | 6 | 5 | 3 | 2.8 / 3.7 | 6 |
| Q16 | `RecentAsync` split lines | 1.0 / 1.7 | 0 | 0 | 0 | 1.0 / 1.4 | – |
| others | Q01, Q11 access; Q08 invoice payment lines; Q09 statements; Q17 attachments; Q18 member profiles | 2.0 (sum) | 7 | | 0 | 2.4 (sum) | 7 |

**200 movements per month**

| Id | Issued by | Total | Rows | Plan rows | KB | Past total | Past rows |
|---|---|---|---|---|---|---|---|
| Q02 | `GetByIdAsync` | 311 / 354 | 18,561 | 18,560 | 11,786 | 326 / 426 | 18,561 |
| Q03 | `BetweenAsync` movements | 20.4 / 35.3 | 687 | 686 | 248 | 62.2 / 83.5 | 2,890 |
| Q04 | `BetweenAsync` split lines | 10.7 / 20.0 | 0 | 65 | 14 | 33.7 / 54.7 | – |
| Q05 | `InvoicePurchasesAsync` movements | 13.6 / 18.2 | 289 | 288 | 109 | 34.4 / 40.8 | 1,273 |
| Q06 | `InvoicePurchasesAsync` split lines | 6.5 / 9.7 | 0 | 0 | 0 | 18.4 / 23.3 | – |
| Q07 | `InvoicePaymentsAsync` | 1.4 / 1.9 | 11 | 10 | 4 | 2.2 / 13.7 | 47 |
| Q10 | `BalanceBeforeAsync` (×2) | 4.5 / 6.1 | 6 | 2 | 0 | 4.0 / 5.3 | 6 |
| Q12 | `ICommandsAnnualBudgetRepository.GetAsync` | 0.5 / 0.7 | 26 | 25 | 5 | 0.4 | 26 |
| Q13 | `ByMonthAsync` (single-line movements) | 3.0 / 4.1 | 651 | 650 | 18 | 2.9 / 4.2 | 671 |
| Q14 | `ByMonthAsync` (split lines) | 3.4 / 4.9 | 187 | 186 | 5 | 3.3 / 5.5 | 182 |
| Q15 | `RecentAsync` top 5 | 8.2 / 11.9 | 6 | 5 | 3 | 7.9 / 15.8 | 6 |
| Q16 | `RecentAsync` split lines | 3.0 / 4.2 | 0 | 0 | 0 | 2.9 / 4.3 | – |
| others | Q01, Q08, Q09, Q11, Q17, Q18 | 2.3 (sum) | 7 | | 0 | 2.9 (sum) | 7 |

**600 movements per month**

| Id | Issued by | Total | Rows | Plan rows | KB | Past total | Past rows |
|---|---|---|---|---|---|---|---|
| Q02 | `GetByIdAsync` | 293 / 334 | 18,561 | 18,560 | 11,786 | 300 / 416 | 18,561 |
| Q03 | `BetweenAsync` movements | 46.2 / 65.5 | 2,048 | 2,047 | 744 | 203 / 245 | 8,606 |
| Q04 | `BetweenAsync` split lines | 24.5 / 33.3 | 0 | 155 | 35 | 127 / 143 | – |
| Q05 | `InvoicePurchasesAsync` movements | 28.7 / 36.1 | 878 | 877 | 332 | 92.1 / 119 | 3,822 |
| Q06 | `InvoicePurchasesAsync` split lines | 14.4 / 21.1 | 0 | 0 | 0 | 44.4 / 68.9 | – |
| Q07 | `InvoicePaymentsAsync` | 1.4 / 3.4 | 11 | 10 | 4 | 2.3 / 2.7 | 47 |
| Q10 | `BalanceBeforeAsync` (×2) | 10.3 / 11.3 | 6 | 2 | 0 | 8.1 / 11.2 | 6 |
| Q12 | `ICommandsAnnualBudgetRepository.GetAsync` | 0.5 / 0.7 | 26 | 25 | 5 | 0.6 | 26 |
| Q13 | `ByMonthAsync` (single-line movements) | 6.1 / 8.1 | 694 | 693 | 19 | 5.8 / 11.8 | 697 |
| Q14 | `ByMonthAsync` (split lines) | 4.2 / 6.7 | 398 | 397 | 11 | 3.5 / 5.2 | 421 |
| Q15 | `RecentAsync` top 5 | 21.2 / 30.4 | 6 | 5 | 3 | 17.8 / 31.8 | 6 |
| Q16 | `RecentAsync` split lines | 7.8 / 11.3 | 0 | 0 | 0 | 6.6 / 10.6 | – |
| others | Q01, Q08, Q09, Q11, Q17, Q18 | 2.3 (sum) | 7 | | 0 | 3.4 (sum) | 7 |

**200r (200 per month, richer account)**

| Id | Issued by | Total | Rows | Plan rows | KB | Past total | Past rows |
|---|---|---|---|---|---|---|---|
| Q02 | `GetByIdAsync` | **3,512 / 4,416** | **266,761** | **266,760** | **169,632** | **3,465 / 4,223** | 266,761 |
| Q03 | `BetweenAsync` movements | 14.9 / 20.6 | 687 | 686 | 249 | 56.2 / 79.8 | 2,890 |
| Q04 | `BetweenAsync` split lines | 7.1 / 11.1 | 0 | 65 | 15 | 29.9 / 52.1 | – |
| Q05 | `InvoicePurchasesAsync` movements | 11.3 / 14.9 | 291 | 290 | 111 | 31.8 / 48.1 | 1,271 |
| Q06 | `InvoicePurchasesAsync` split lines | 5.3 / 7.4 | 0 | 0 | 0 | 16.5 / 31.2 | – |
| Q07 | `InvoicePaymentsAsync` | 1.2 / 1.6 | 11 | 10 | 4 | 1.9 / 10.4 | 47 |
| Q10 | `BalanceBeforeAsync` (×2) | 4.0 / 5.0 | 6 | 2 | 0 | 3.6 / 4.7 | 6 |
| Q12 | `ICommandsAnnualBudgetRepository.GetAsync` | 0.4 / 1.0 | 26 | 25 | 5 | 0.5 | 26 |
| Q13 | `ByMonthAsync` (single-line movements) | 2.7 / 5.1 | 833 | 832 | 23 | 2.8 / 9.2 | 852 |
| Q14 | `ByMonthAsync` (split lines) | 2.9 / 4.3 | 195 | 194 | 5 | 3.0 / 3.2 | 192 |
| Q15 | `RecentAsync` top 5 | 6.7 / 8.8 | 6 | 5 | 3 | 6.4 / 8.1 | 6 |
| Q16 | `RecentAsync` split lines | 2.5 / 3.2 | 0 | 0 | 0 | 2.4 / 3.0 | – |
| others | Q01, Q08, Q09, Q11, Q17, Q18 (+ Q19 in some requests) | 2.2 (sum) | 7 | | 0 | 2.7 (sum) | 7 |

### Main SQL statements (shortened)

**Q02 — `GetByIdAsync`.** `QueryHelper` runs `AsNoTracking().FirstOrDefaultAsync`. The six `AutoInclude` navigations in `AccountConfig` are then joined into one statement:

```sql
SELECT [s1].*, [s2].*, [i].*, [a1].*, [s3].*, [s4].*
FROM (SELECT TOP(1) [a].*, [c].* FROM [Accounts].[Account] AS [a]
      INNER JOIN [Accounts].[Currency] AS [c] ON ... WHERE [a].[IsDeleted] = 0 AND [a].[Id] = @id) AS [s1]
LEFT JOIN (AccountCategory ⋈ Category)                    AS [s2] ON [s1].[Id] = [s2].[AccountId]
LEFT JOIN [Accounts].[Invite]                              AS [i]  ON [s1].[Id] = [i].[AccountId]
LEFT JOIN [Accounts].[AccountUser]                         AS [a1] ON [s1].[Id] = [a1].[AccountId]
LEFT JOIN (AccountPaymentMethod ⋈ PaymentMethod)           AS [s3] ON [s1].[Id] = [s3].[AccountId]
LEFT JOIN (AccountSubCategory ⋈ SubCategory ⋈ Category)    AS [s4] ON [s1].[Id] = [s4].[AccountId]
ORDER BY [s1].[Id], [s1].[Id0], [s2].[AccountId], [s2].[CategoryId], [s2].[Id], [i].[Id], [a1].[AccountId], ...
```

The five collections are independent, so the result has max(1, categories) × max(1, subcategories) × max(1, payment methods) × max(1, members) × max(1, invites) rows. The counts match exactly: 10 × 58 × 16 × 2 × 1 = 18,560, and 15 × 78 × 19 × 3 × 4 = 266,760. Each row is about 650 bytes over the wire.

**Q03/Q04 — `BetweenAsync`** loads full `FinancialMovement` entities with SubCategory → Category, PaymentMethod and Lines → SubCategory → Category, as a split query:

```sql
SELECT [f].* (all 25 columns), [s0].*, [c0].*, [p0].*
FROM [Accounts].[FinancialMovement] AS [f] LEFT JOIN SubCategory/Category/PaymentMethod ...
WHERE [f].[AccountId] = @account AND [f].[IsDeleted] = 0 AND [f].[Date] >= @from AND [f].[Date] < @to
ORDER BY [f].[Id], ...
```

The window is from min(selected month − 2 months, today) to max(selected month end + 2 months, today + `upcomingDays`). For the current month that is about 5 months. For a month 12 months ago it runs from 14 months back to today, which is why the past-month view reads 4× more rows.

**Q05/Q06 — `InvoicePurchasesAsync`.** The same entity shape, filtered on an expression that cannot use an index:

```sql
WHERE [f].[AccountId] = @account AND [f].[IsDeleted] = 0 AND [f].[PaymentMethodId] IN (@cards1, @cards2, @cards3)
  AND [f].[InvoiceYear] IS NOT NULL
  AND ([f].[InvoiceYear] * 12 + [f].[InvoiceMonth]) - 1 >= @fromIndex AND (...) - 1 <= @toIndex
ORDER BY [f].[Date], [f].[Id], ...
```

**Q10 — `BalanceBeforeAsync`** (run twice) and **Q13/Q14 — `ByMonthAsync`** aggregate in the database, which is good. However, they filter on `Status` and `Date` over the account's whole history (Q10) or a whole year (Q13/Q14):

```sql
SELECT [f].[Type], SUM([f].[Value]) FROM [Accounts].[FinancialMovement] AS [f] INNER JOIN PaymentMethod ...
WHERE [f].[AccountId] = @account AND [f].[IsDeleted] = 0 AND [f].[Date] < @before AND [f].[Status] = @realized AND [p0].[Kind] <> 3
GROUP BY [f].[Type]
```

**Q15/Q16 — `RecentAsync`.** `TOP(5) ... ORDER BY [f].[CreatedAt] DESC` over the account's movements, then the full entity shape.

### Execution plan findings (current month, 600 per month)

The actual plans are `plans-600/Q02.sqlplan` … `Q18.sqlplan` in the run output.

- **Q02.** CPU 48 ms, elapsed 178 ms, 1,484 logical reads. Of those reads, 1,149 are a worktable used for the sort of the wide joined result. SQL Server itself does little work. The cost is in streaming 11.8 MB and materializing 18,560 rows in EF.
  - In 200r the same statement takes CPU 634 ms, elapsed 1,788 ms and 11,373 reads (10,815 of them worktable), and sends 169.6 MB.
- **All `FinancialMovement` reads are clustered index scans of the whole table** (849 pages at 600 per month): Q03, Q04, Q05, Q06, Q10, Q13, Q14, Q15 and Q16.
  - Q10 and Q15/Q16 scan about 14,000 rows to return 2 rows and 5 rows.
  - The existing indexes are not used:
    - `(AccountId, Date)` is not used because it does not cover the 25 projected columns, so a seek would need too many key lookups.
    - `(AccountId, PaymentMethodId, InvoiceYear, InvoiceMonth)` is not used because the invoice filter is the expression `(InvoiceYear*12+InvoiceMonth)-1`.
  - **Production has many accounts in the same table, so each of these scans would read every account's movements.** This benchmark has one account, so the table holds only that account's rows and it cannot show that effect (see section 6).
- SQL Server's missing-index suggestions, with estimated impact:
  - Q03: `(PaymentMethodId, AccountId, IsDeleted, Date)` + includes — 68%.
  - Q05: `(PaymentMethodId, AccountId, IsDeleted, InvoiceYear)` + includes — 70%.
  - Q10: `(Status, AccountId, IsDeleted, Date) INCLUDE (PaymentMethodId, Value, Type)` — 77%.
  - Q13: `(Status, PaymentMethodId, AccountId, IsDeleted, Date, SubCategoryId) INCLUDE (Value)` — 90%.
  - Q14: `(Status, AccountId, IsDeleted, Date) INCLUDE (PaymentMethodId)` — 77%.
  - Q16: `(AccountId, IsDeleted) INCLUDE (SubCategoryId, PaymentMethodId, CreatedAt)` — 36%.
- Q03 at 600: elapsed 20 ms in SQL Server but 46 ms in the app. The difference is EF materializing 2,047 full entities with their includes.
- **No N+1.** The request always runs 19 statements, at every size and for both months. The count depends only on the code paths taken, not on the data.
- **No repeated work per row** in memory. The exclusive in-memory and mapping time is 0.4–2.5 ms.
- Small duplicates:
  - Access is resolved twice: Q01 by the pipeline and Q11 by `IMemberPermissions.HasAsync`.
  - `BalanceBeforeAsync` runs twice.
  - Each costs under 1 ms locally.

## 5. Experiment: loading the Account without the cartesian product

The benchmark timed the same `Account` load (30 runs, fresh context each time, current dataset) in three variants:

| Variant | 50 | 200 | 600 | 200r | Bytes received (standard / 200r) | Statements |
|---|---|---|---|---|---|---|
| As `GetByIdAsync` loads it today (single query, all auto-includes) | 252 / 305 | 279 / 333 | 254 / 313 | 3,778 / 4,101 | 12,069,104 / 173,704,040 | 1 |
| Same includes with `AsSplitQuery()` | 1.6 / 4.5 | 1.6 / 4.0 | 1.5 / 3.0 | 1.9 / 3.9 | 18,768 / 24,541 | 6 |
| Only currency, classification and payment methods (`IgnoreAutoIncludes`, split) | 1.9 / 2.7 | 1.3 / 2.0 | 2.2 / 3.8 | 2.1 / 2.9 | 18,094 / 23,508 | 4 |

Split loading cuts this stage by 99.4–99.95% and the bytes by 640× (standard) and 7,000× (200r). The time no longer depends on the shape of the account.

## 6. Encryption hypothesis: refuted

The epic's hypothesis was "loading and decrypting all the user's movements in memory on every request". The evidence below refutes it.

- **No encryption in the Budget module.**
  - A search of `Src/Budget` for `Encrypt`, `Protect`, `DataProtection` and Always Encrypted settings finds nothing.
  - The only encryption code in the repository is in ConfigVault (`VaultCrypto`, secrets) and Identity (TOTP and external provider secrets).
  - The value converters on Budget entities (`Andor.Foundation.Infrastructure/Converters.cs` and the id converters in `Config/*`) only wrap strings and GUIDs in value objects.
- **No significant in-memory cost.** `DashboardService.GetAsync` minus its I/O children takes 0.4–2.5 ms at every size. Serializing the response takes ≤0.3 ms median.
- **Movements are not all loaded.**
  - Balances and budget actuals are aggregated in SQL (Q10, Q13, Q14).
  - Lists are loaded by date window or invoice window.
  - The partly true part: the past-month view materializes about 14 months of movements as full entities (8,606 rows at 600 per month) and costs 200 ms there. That is a window and projection problem (cause 2 below), not decryption.

## 7. What this benchmark could not measure

- **Production (Azure SQL, App Service, network).** Locally, LocalDB and the app share memory. In production the 11.8–166 MB of the account load crosses a network, and the bandwidth of the database tier limits it.
  - Rough estimate, not measured: at 10–50 MB/s effective, 166 MB alone is 3–17 s per call, and a larger account multiplies that.
  - The ~40 s reported in production is consistent with this cause, together with the other account-scoped calls that pay it too (next points). It has not been confirmed.
- **The real account's shape.** Rows grow as the product of five counts, so a modestly larger account explodes. For example, 20 categories × 100 subcategories × 20 payment methods × 3 members × 10 invites = 1.2 M rows, about 780 MB (estimate).
  - The benchmark cannot tell how many invites a real account keeps: whether accepted, expired and revoked invites stay in the table.
  - **Next step for whoever has production access:** count those five collections for the affected account and look at `sys.dm_exec_query_stats` for the Q02 statement. These counts are not secrets, but this task was not allowed to touch other databases.
- **Many accounts in one table.** The plans above scan the whole `FinancialMovement` table. With one account that equals the account's rows; in production it is every account's rows. Index choices may also differ with real statistics.
- **Concurrent requests.** The front end loads the dashboard together with other account-scoped endpoints (about 20 application services call `GetByIdAsync`), and each repeats the cartesian load. This was measured one request at a time.
- **Browser, network latency, TLS, Application Insights, EF logging at production levels.** None of these are part of this host.

## 8. Causes ranked by share

The shares below are the measured stage time divided by the measured HTTP total, in this local setup. Production shares will differ, because cause 1 also scales with network bandwidth (section 7).

| # | Cause | Evidence | Share: 600 current / 600 past / 200r current | Feature |
|---|---|---|---|---|
| 1 | **Cartesian single-query load of the `Account` aggregate** in `GetByIdAsync` (six `AutoInclude` collections, no split). Also paid by every other account-scoped endpoint. | Q02: 18,560 rows / 11.8 MB, or 266,760 rows / 166 MB; rows = product of collection counts; split query: ~2 ms / 18–25 KB | **70% / 48% / 98%** | F3 |
| 2 | **`BetweenAsync` loads full entities over a wide window, with a clustered scan.** In a past-month view the window runs up to today. | Q03/Q04: 2,047 rows (current) and 8,606 rows (past) at 600; EF time is 2.3× SQL time; missing index 68% | 11% / 32% / <1% | F2 + F3 |
| 3 | **`InvoicePurchasesAsync` filter cannot use an index**, and it loads full entities over a window of up to 6 invoices | Q05/Q06: clustered scan; `(InvoiceYear*12+InvoiceMonth)-1`; 877 / 3,822 rows | 7% / 15% / <1% | F3 |
| 4 | **`RecentAsync` sorts the whole history** to take 5 rows | Q15/Q16: scans 14,239 rows; no `(AccountId, CreatedAt)` index | 5% / 3% / <1% | F3 |
| 5 | **Whole-history and whole-year aggregates scan the table** (`BalanceBeforeAsync` ×2, `ByMonthAsync`) | Q10, Q13, Q14: clustered scans; missing indexes 77–90% | 5% / 3% / <1% | F3 (F4 only if it grows) |
| 6 | Everything else: access ×2, statements, attachments, profiles, in-memory work, serialization, framework | 0.3–1 ms each | 2% / 1% / <1% | – |

The payload is not a cause: 28–137 KB. Most of the 137 KB at 600 per month is the 478 card purchases listed in the cards block.

## 9. Recommendations for F2–F5

**F3 first, before F2.** If the endpoints were split first, each new endpoint would call `GetByIdAsync` and repeat the cartesian load, making the problem worse. Every expected gain below is an estimate: the measured total, minus the measured time of the stage removed, plus the measured time of its replacement. F3 should re-measure with this benchmark.

1. **F3.1 — Stop the cartesian product in `GetByIdAsync`.** This is the most important fix.
   - Add `.AsSplitQuery()` in `QueryHelper.GetByIdAsync`, or set `UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)` on the `AccountsContext` options so that no other aggregate load can regress. `CommandsAccountRepository` already uses `AsSplitQuery`.
   - Expected, from the measured experiment:

     | Request | Today | After F3.1 (estimate) |
     |---|---|---|
     | 600 current month | 422 ms | ~130 ms |
     | 600 past month | 628 ms | ~330 ms |
     | 200r | 3,570 ms | ~60 ms |

     In production it removes 11–166 MB per call (more for larger accounts) from every account-scoped endpoint, not only the dashboard. This is the step most likely to remove most of the ~40 s. It is an estimate until it is measured there.
   - Then give the dashboard a narrow read that loads only what it uses: the currency, `BillingOwnerUserId` and the credit-card payment methods. It does not need members, invites or the classification. This saves the remaining ~2 ms and 18 KB, and the dashboard no longer depends on how the aggregate grows.
2. **F3.2 — Indexes and sargable filters on `FinancialMovement`.** Design them from these plans, not from the raw missing-index suggestions, which put `PaymentMethodId` or `Status` first and would multiply indexes.
   - **Invoice filter.** Make it sargable: replace `(InvoiceYear*12+InvoiceMonth)-1 BETWEEN` with a persisted computed column `InvoiceIndex` and an index on `(AccountId, PaymentMethodId, InvoiceIndex)`, or with explicit year/month bounds. This applies to Q05–Q08, and Q09 has the same pattern on `CardInvoiceStatement`.
   - **Recent.** Add an index on `(AccountId, CreatedAt DESC)` filtered on `IsDeleted = 0` (Q15/Q16).
   - **Aggregates.** Add an index on `(AccountId, Status, Date) INCLUDE (Type, Value, PaymentMethodId, SubCategoryId)` for Q10, Q13 and Q14.
   - **`BetweenAsync`.** Project to the columns the dashboard uses instead of full entities with three include paths. That lets `(AccountId, Date)` with a small INCLUDE list be used as a seek.
   - Expected (estimate): the movement queries cost 120 ms (current) and 330 ms (past) at 600 per month. A seek plus projection should take each to a few ms. In production, it stops these queries from scanning every account's movements, which this benchmark cannot show.
3. **F2 — Split the endpoint, and narrow the windows while doing it.**
   - Suggested endpoints:
     - summary (balances, categories, weekly flow) for the selected month only;
     - upcoming (today + `upcomingDays`);
     - cards and invoices (the purchases list is the largest part of the payload);
     - budget versus actual;
     - recent.
   - Today a single `BetweenAsync` window covers both the selected month and "upcoming from today". In a past-month view that is why it spans 14 months. Separate endpoints remove that coupling.
   - Expected (estimate): the past-month request falls to about the current-month cost. The page also renders progressively, and one slow block no longer delays the others.
4. **F4 — Precomputed monthly summary: not needed now.** With the F3.2 index, the whole-history balance (Q10) and the yearly actuals (Q13/Q14) are range seeks over the account's rows. Revisit only if, after F3, Q10 + Q13 + Q14 measure over about 50 ms for real accounts with several years of history.
5. **F5 — Cache: optional, low value after F3.** The data that is expensive today (the aggregate) becomes about 2 ms. Caching the dashboard response would add invalidation work on every movement change, and the `AccountHub` real-time events already drive refetches.
   - The only cheap win is to resolve access once per request instead of twice (Q01/Q11), which saves under 1 ms locally.

## 10. After F3.2 — indexes and narrow movement reads

Measured with the same benchmark on the same data: each size was restored from the backup taken by the "before" run (origin/main with F3.1), then migrated, on the same UTC day. Sizes 600, 200r and 50, 24 months of history.

### What changed

- **Migration `DashboardMovementIndexes`.** It rebuilds four existing indexes with INCLUDE columns and adds one new index:
  - `FinancialMovement (AccountId, Date)`;
  - `(AccountId, PaymentMethodId, InvoiceYear, InvoiceMonth)`;
  - `(AccountId, InvoiceCardId, InvoiceYear, InvoiceMonth)`;
  - `FinancialMovementLine (FinancialMovementId)`;
  - new: `(AccountId, CreatedAt DESC) WHERE IsDeleted = 0`.

  It adds no column and no computed column.
- **`BetweenAsync`.** It reads only the selected month and the upcoming window, instead of one span covering both. It reads a flat projection (`DashboardMovement`):
  - the movements come from a single join-free index range;
  - payment methods, subcategories with their category, and split lines are then read by key.

  The soft-delete behavior of the old joins is kept.
- **Invoice reads.** A range on `InvoiceYear` is added next to the exact month-index filter, so the reads seek. Payments return only the paid (card, year, month) of the listed cards.
- **Budget split lines.** These are read only for movements without a subcategory, which is a domain invariant.

### Headline (ms, median / p95, warm)

| Size | Current month HTTP before → after | DB total before → after | Rows read | SQL MiB | Month 12 months ago HTTP before → after |
|---|---|---|---|---|---|
| 600 | 230 / 317 → **63 / 80** | 307 / 425 → 58 / 78 | 4,074 → 2,782 | 1.1 → 0.2 | 373 / 567 → **83 / 103** |
| 200r | 90 / 114 → **38 / 47** | 120 / 158 → 41 / 56 | 2,062 → 1,745 | 0.4 → 0.1 | 196 / 252 → **44 / 51** |
| 50 | 42 / 58 → **28 / 40** | 57 / 86 → 34 / 48 | 705 → 664 | 0.1 → 0.1 | 66 / 78 → **31 / 37** |

The response bodies are byte-identical before and after. For each size, 15 requests were compared after blanking `traceId`:

- months 0, −1, −2, −11, −12, −13, −23, −24, +1, +2 and +3;
- January and December across three years;
- `upcomingDays` 7 and 30.

### Movement stages at 600 per month (inclusive, ms, median / p95)

| Stage | Current before | Current after | Past before | Past after |
|---|---|---|---|---|
| `BetweenAsync` | 102 / 135 | 9.3 / 15.4 | 202 / 317 | 11.8 / 23.4 |
| `InvoicePurchasesAsync` | 50.1 / 75.3 | 10.6 / 13.0 | 96.7 / 141 | 30.8 / 37.9 |
| Invoice payments (`PaidInvoicesAsync`) | 2.7 / 5.7 | 1.2 / 1.9 | 2.7 / 10.4 | 1.3 / 2.0 |
| `BalanceBeforeAsync` (×2) | 14.2 / 23.5 | 10.1 / 13.3 | 9.6 / 20.6 | 8.0 / 13.0 |
| `ByMonthAsync` | 15.1 / 31.0 | 10.3 / 14.5 | — | 10.0 / 15.0 |
| `RecentAsync` | 26.8 / 59.1 | 1.9 / 3.1 | 21.1 / 38.9 | 1.9 / 2.6 |

### Plans

Measured on the current month at 600 per month.

- **Between.** The read seeks `(AccountId, Date)`: 584 rows and 15 logical reads. Before, it was a clustered scan reading 849 pages.
- **Purchases.** Three seeks on the payment-method index return 875 rows.
- **Payments.** These seek the `InvoiceCardId` index.
- **Recent.** This seeks the new `CreatedAt` index: 5 rows, then 5 key lookups.
- **Balance.** `BalanceBeforeAsync` seeks `(AccountId, Date)` and reads the whole history before the month (13,425 rows). That is inherent to a running balance. F4 would remove it if it ever matters.
- **Split lines in a small table.** The split-line reads (`BetweenAsync` and the budget split aggregation) scan the 14-page lines index, because in this one-account database a scan is cheaper than the seeks. With many accounts the same plan is costed against a much larger table, and the index allows a seek per movement.

### Not done, and why

- **No persisted computed `InvoiceIndex`.**
  - The component tests run on EF InMemory, which cannot evaluate a persisted computed column.
  - The column would change every movement write.
  - Adding it would rewrite the table.

  The year range plus the existing (year, month) keys already seek.
- **No `(AccountId, Status, Date)` index.** The missing-index suggestions put `Status` or `PaymentMethodId` first. With the wide `(AccountId, Date)` index they would only duplicate it.
- **The month blocks are still aggregated in memory, not in SQL.** These are weekly flow, categories and upcoming. Their tie order and decimal formatting are part of the byte-identical response. The reads that feed them are now a few ms.
