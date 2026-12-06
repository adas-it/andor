# Quality baseline: build warnings and test coverage

Measured on 2026-12-06 at `main` 00c0eda. Sources:
- **CI**: run [47364730627](https://github.com/adas-it/andor/actions/runs/47364730627). That is PR #21, the last run with the full matrix; a push to `main` only builds the modules it changes, so the latest `main` run, 47567333214, built Subscriptions only.
- **Local**: `dotnet build Andor.slnx -c Release --no-incremental`, .NET SDK 10.0.404.
- **SonarCloud**: the `main` analysis of the 11 `adas-it_andor-*` projects.
- **Local coverage**: `dotnet-coverage collect -f xml` per CI matrix module, as `build.yml` does.

## 1. Build warnings

### CI (reference run)

722 unique warnings (file + line + column + code). GitHub prints most of them twice, once as a `##[warning]` annotation and once as plain text; those count once here.

| Code | Count | What |
|---|---|---|
| xUnit1051 | 536 | test calls without `TestContext.Current.CancellationToken` |
| CS8618 | 55 | non-nullable member not initialized |
| CS8602 | 32 | dereference of a possibly null value |
| CS8604 | 29 | possibly null argument |
| CS8600 | 21 | null converted to a non-nullable type |
| CS8601 | 15 | possibly null assignment |
| xUnit2013 | 6 | `Assert.Equal` used to check a collection size |
| CS8620 | 5 | nullability mismatch in an argument |
| CS8619 | 4 | nullability mismatch in a value |
| CS8603 | 3 | possibly null return |
| S6964 | 2 | under-posting: value-type property in a controller input |
| NU1903 | 2 | `Microsoft.AspNetCore.SignalR.Common` 10.0.9 has a high severity vulnerability (GHSA-334f-vvp4-7g6p) |
| CS8622 | 2 | nullability mismatch in a delegate |
| S8747 | 2 | migration narrows the `Email` column |
| MSB3277 | 1 | `Microsoft.OpenApi` version conflict in `Andor.Identity.Tests` |
| CS9113, S101, CS8629, CS8634, xUnit1026, xUnit2002, xUnit2031 | 1 each | |

By job: Accounts 408, Subscriptions 93, User Identity 67, Communications 35, Chat 34, Onboarding 33, Users Service 23, Configurations 22, Investments 7, Goals 0, Tasks 0.

### Local build of the whole solution

866 unique warnings in `.cs` files, plus 20 Sonar warnings in AdminPortal `.razor` files that the first count missed (S3358 9, S2365 5, S3267 3, S1121, S1854, S2930). Against the CI list:
- **5 only in CI:**
  - S8747 ×2, S6964, MSB3277 and one xUnit1051 at shifted lines. These are the same warnings, moved by later commits.
  - S8747 appears only in CI: there it comes from the Sonar scanner's rule set, not from the local analyzer configuration.
- **149 only local:**

| Group | Count | Why it is not in CI |
|---|---|---|
| xUnit1051 | 28 | tests added to `main` after the reference run |
| Sonar rules (S*) | 109 | `SonarAnalyzer.CSharp` comes from `Directory.Build.props` and reports its default rules as build warnings. In CI, `dotnet-sonarscanner begin` replaces that rule set with the SonarCloud quality profile and sends the issues to SonarCloud instead of the build log. |
| CS0618 | 12 | `Andor.AppHost`: the obsolete `AddProject<T>(builder, name)` overloads. The AppHost is not in the CI matrix. |
| ASPIRE012 | 1 | `Andor.AppHost` uses the obsolete `Aspire.AppHost.Sdk` |

Local Sonar warnings by rule: S3358 27, S1135 6, S108 6, S2094 5, S6932 5, S4581 5, S3267 4, S1118 4, S1075 4, S2365 3, S3236 3, S6562 3, S1117 3, and 2 or fewer for each of 26 more rules.

Local warnings by area:

| Area | Warnings | Main codes |
|---|---|---|
| Tests/Budget | 323 | xUnit1051 298 |
| Src/Budget | 141 | CS8618 47, S3358 18, CS8604 15 |
| Tests/Subscriptions | 94 | xUnit1051 |
| Tests/Administrations/Identity | 64 | xUnit1051 63, MSB3277 |
| Tests/Chat | 34 | xUnit1051 |
| Tests/Onboarding | 32 | xUnit1051 |
| Tests/Administrations/Configurations | 21 | xUnit1051 |
| Src/Shared | 20 | CS8618, CS8602, CS8603 |
| Tests/Common | 17 | CS8600 |
| Src/Subscriptions | 16 | S3358, S1117 |
| Src/Administrations/Aspire | 14 | CS0618 12 |
| Src/Administrations/Identity, Src/Communications | 14 each | Sonar rules, nullable |
| other areas | under 13 each | |

**Phase 1 scope:** the target is `--no-incremental` with 0 warnings. It therefore covers the CI warnings plus the local-only ones: compiler (CS0618), Aspire (ASPIRE012) and Sonar rules that show up in the build. Two exceptions need the owner:
- S1135, which flags TODO comments: clearing it means doing the TODO work or deleting the note;
- rules that change an API contract (S6964, S101).

## 2. SonarCloud (main)

| Project | Coverage | Lines to cover | Uncovered | of which `Src/Shared` (to cover / uncovered) | LOC | Bugs | Quality Gate |
|---|---|---|---|---|---|---|---|
| accounts | 73.2% | 8,720 | 2,336 | 907 / 251 | 27,094 | 1 | ERROR: new coverage 72.7%, new reliability C |
| subscriptions | 52.3% | 2,681 | 1,278 | 880 / 635 | 10,601 | 0 | ERROR: new coverage 66.7% |
| chat | 39.5% | 2,029 | 1,227 | 880 / 703 | 8,690 | 0 | ERROR: new coverage 40.9% |
| users-identity | 33.5% | 3,348 | 2,227 | 784 / 560 | 11,450 | 2 | ERROR: new coverage 34.3%, new security D |
| communications | 33.4% | 4,733 | 3,151 | 907 / 587 | 17,542 | 0 | ERROR: new coverage 36.7% |
| configurations | 30.1% | 1,901 | 1,329 | 812 / 555 | 7,961 | 0 | ERROR: new coverage 29.3% |
| onboarding | 22.5% | 3,427 | 2,655 | 907 / 450 | 12,938 | 1 | ERROR: new coverage 10.3%, new reliability C |
| investments | 19.7% | 1,519 | 1,219 | 879 / 724 | 7,543 | 0 | ERROR: new coverage 21.6% |
| user-service | 9.1% | 1,622 | 1,475 | 915 / 816 | 7,915 | 0 | ERROR: new coverage 37.5% |
| tasks | 1.7% | 419 | 412 | 89 / 82 | 4,339 | 0 | OK: new coverage 87.5% |
| goals | 0.3% | 2,724 | 2,717 | 743 / 736 | 10,870 | 0 | ERROR: new coverage 28.0% |
| **sum** | **39.5%** | **33,123** | **20,026** | **8,703 / 6,099** | | 4 | 10 of 11 in ERROR |

Gate conditions, all on new code:
- coverage ≥ 80%;
- reliability, security and maintainability ratings A;
- duplication ≤ 3%;
- 100% of hotspots reviewed.

Findings that keep projects in ERROR apart from coverage:
- **Reliability C**, accounts and onboarding: S8747 on migrations that narrow `Email` (`20260831124806_UpdateAccountsSchema.cs:13`, `20260831104429_NewMigration.cs:13`). These are applied migrations, so changing them needs the owner's go-ahead.
- **Security D**, users-identity: two findings, both for the owner to decide:
  - S4790 "use a stronger hashing algorithm" in `TotpMfaService.cs:145`. It is HMAC-SHA1, which RFC 6238 requires for authenticator-app TOTP, so it is likely a false positive to mark in Sonar.
  - S2068 "hard-coded credential" on `BootstrapAdministrator.DefaultPassword = "changeme"`.
- Other open reliability issues: S6964 in `MembersController.cs:20` and `InitialPasswordController.cs:54`; S6932 in three accounts controllers.

### Total without double counting

> **Corrected in `coverage-plan.md`.** The estimate below only removes the `Src/Shared` repeats. Per-file data from SonarCloud shows more files counted by several projects (the Accounts domain in communications, onboarding and goals; AdminPortal JavaScript and `build/*.ps1` in all 11). Each file counted once, the total is **16,708 lines at 65.8%**, and 90% needs about **4,050** more covered lines, not ~11,650.

`Src/Shared` belongs to every Sonar project, so the sum counts it 11 times.

| View | Lines to cover | Covered | Coverage |
|---|---|---|---|
| Sum of the 11 projects (Sonar) | 33,123 | 13,097 | 39.5% |
| Without the repeats: module code (24,420 to cover, 10,493 covered) plus `Src/Shared` once (~915 to cover, ~656 covered at its best project, accounts) | ~25,335 | ~11,149 | **~44.0%** |

To reach 90%:

| Target | Additional lines to cover |
|---|---|
| 90% of the total, no repeats | about **11,650** |
| 90% in each of the 11 projects | about **16,700** |

Per-project 90% costs about 5,000 lines more. Each project counts `Src/Shared` with only that module's tests, so shared code would have to be covered again by every module's tests.

## 3. Tests and local coverage

All test projects in the CI matrix pass. No failing or flaky test seen:

| Module (CI matrix key) | Test projects | Tests | Passed | Skipped |
|---|---|---|---|---|
| accounts | 7 | 624 | 620 | 4 |
| userIdentity | 3 | 142 | 142 | 0 |
| subscriptions | 3 | 133 | 133 | 0 |
| communications | 5 | 98 | 98 | 0 |
| configurations | 3 | 75 | 75 | 0 |
| onboarding | 6 | 62 | 62 | 0 |
| userService | 3 | 36 | 36 | 0 |
| chat | 2 | 35 | 35 | 0 |
| assets | 3 | 17 | 17 | 0 |
| goals | 2 | 15 | 15 | 0 |
| tasks | 2 | 15 | 15 | 0 |

The shared test projects run again in several modules, so the rows add up to more than the distinct tests.

**Local coverage** (`dotnet-coverage`, `Src/` only, files marked `<auto-generated>` left out as Sonar does):

| Module | Lines to cover | Covered | Coverage |
|---|---|---|---|
| accounts | 13,163 | 9,390 | 71.3% |
| subscriptions | 3,692 | 2,102 | 56.9% |
| chat | 2,496 | 1,227 | 49.2% |
| userService | 430 | 211 | 49.1% |
| onboarding | 2,306 | 1,106 | 48.0% |
| configurations | 1,711 | 778 | 45.5% |
| communications | 5,501 | 2,324 | 42.2% |
| userIdentity | 3,925 | 1,498 | 38.2% |
| assets | 1,264 | 443 | 35.0% |
| goals, tasks | 39 | 9 | 23.1% |
| total without repeats | 25,728 | 15,930 | 61.9% |

Local and Sonar numbers differ for two reasons:
1. dotnet-coverage only reports the assemblies the tests load. Projects no test touches are missing from the local numbers but counted as uncovered by Sonar: the `*.Service` entry points, Function apps, AdminPortal and all of Goals.
2. dotnet-coverage counts every line of a multi-line statement, while Sonar counts executable lines.

**SonarCloud stays the reference** for the goal and the gate. The local run is for finding the uncovered code and for checking each wave before its PR.

## 4. CI matrix and test projects

- Every test project in `Andor.slnx` is in `.github/ci-matrix.json`. The only ones left out are `Andor.ComponentTests.Common` and `Andor.TestsUtil`, which are libraries.
- **Goals and Tasks at 0%:** their test projects hold only a placeholder test:
  - Goals: `PlaceholderTests.cs`, which references `Andor.Goals.Domain` but never uses it;
  - Tasks: `UnitTest1.cs`, which references `Andor.Tasks.Service`.

  The CI log shows "Total tests: 1" each. No code of either module runs in a test.
- `CLAUDE.md` says the CI covers Accounts, Assets and Users only; the matrix has 11 modules.

## 5. Open PRs

`gh pr list` on 2026-12-06: no open PRs in `adas-it/andor`. Local branches with work in progress, not on `main`:
- `fix/245-resend-code-after-wrong-code`
- `fix/251-account-last-movement`
- `fix/257-account-split-query`

These come from the e2e QA phases. They touch Onboarding (#245) and `Src/Budget/Andor.Accounts.*` (#251, #257), and may conflict with the warnings branch in `AccountQueriesRepository.cs` and the Accounts query services.

## 6. Decisions for the owner

1. S1135 (6 TODO comments) and the API-contract rules (S6964 ×2, S101 ×2): do the work, change the contract, or keep the warning.
2. S8747 on two applied migrations, and S4790/S2068 in Identity, which keep three projects' gates in ERROR regardless of coverage.
3. Coverage target: 90% of the total without repeats (~11,650 lines), or 90% per project (~16,700 lines). See `coverage-plan.md`.
