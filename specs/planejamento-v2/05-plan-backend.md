# 05 · Plan, backend part

Each phase goes to production by itself, and before the kenobi part of the same phase. Only Lucas merges. Section numbers are of `04-backend.md`.

| Phase | Delivers | Sections | Main proof |
|---|---|---|---|
| 0 Fixes | B-01, B-03, B-04 with the one-off job, B-08, B-09, B-10, B-11, B-12; ADR about the pattern of Assets, Goals and Tasks | 2, 9.1, 9.2 | The examples of section 2 as tests that failed before |
| 1 Tasks with cost | New fields, pay, undo, match, delete, batch, B-06, money set aside, plan summary without parts, `expected-movement` endpoints, `PlanningTaskId`, consumer of movement events | 3, 6.7, 7 | Table of 3.4 (€ 94.60); one payment = one movement; pay twice, event twice |
| 2a Assets | Person and Pet, new columns, appearance, cover, notes, saved templates, calendar | 3.5, 4 | Net worth does not change with a child; encrypted texts |
| 2b Deletion | Deletion events and their consumers (B-07) | 7 | No dangling id; paid movements stay |
| 3 Projects | Project columns, budget 0, progress from the summary | 5, 9.5 | Old goals unchanged |
| 4a Brokers | Signed transfers everywhere, area Investments, ledger, transfers, merge | 6.1, 6.2, 9.4 | Example of 6.2 forward and back; retry creates one |
| 4b Parts | Parts, targets, link to asset or project; goals funded by parts | 6.3, 5 | 750 divided in 428.57 / 214.29 / 107.14 |
| 5 Holdings | Holdings, trades, currency, rates | 6.4, 6.5 | Average 9.80 and 49.60; no rate, no total |
| 6 Chat | Topic by subject, archive, deleted subject, events | 8 | Two first messages at the same time = one topic |
| 7 Clean-up | Remove unused fields after confirming that kenobi and the mobile app do not use them; update `docs/docs/domains` (`goals`, `investing`, `personal-assets`, `chat`) and `CLAUDE.md` | all | – |

## Criteria of the backend

They complete the ones of kenobi. Given / When / Then, each with a test.

| Id | Given | When | Then |
|---|---|---|---|
| BE-01 | Owner, Editor, Viewer and a stranger | each calls every new endpoint | the table of section 10 |
| BE-02 | an id of another account | it is used in the path, in the body or in `existingMovementId`, `subjectId`, `partId` | "not found" or 403, nothing changes, nothing of the other account in the answer or in the log |
| BE-03 | rows in the shape of `main` | the migration runs | same count and same sums, no row deleted, old answers have the same values |
| BE-04 | the kenobi version in production | it calls the new andor | every request of today still works |
| BE-05 | an event delivered twice, or late | the consumer handles it | the result is the one of a single delivery |
| BE-06 | Accounts is not available | a task with cost or a transfer is saved | the task stays with warning 6206; the transfer stores nothing; a retry with the same id creates one |
| BE-07 | two people edit the same record | the second one saves | 6099, 6199 or 6299, and nothing is overwritten |
| BE-08 | a possible but unusual value (over the balance, over 100%, over the budget) | it is saved | 200 with a warning |
| BE-09 | names, notes and details | anything is logged or fails | they are not in the log |
| BE-10 | every numeric example of `04-backend.md` | the tests run | the same number to the cent |

## Checks

`dotnet build Andor.slnx` and `dotnet test` of the touched modules; migration on an empty database and on one with old rows; Service Bus topics and subscriptions of the phase listed for Lucas before the merge.
