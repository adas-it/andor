# Coverage plan

Goal: 90% line coverage of the whole backend without counting a file twice, plus how far each of the 11 SonarCloud projects gets. Measured on 2026-12-06 from SonarCloud `main`, per file (`api/measures/component_tree`, metrics `lines_to_cover` and `uncovered_lines`) for all 11 projects.

## 1. Where the lines really are

`baseline.md` estimated the total without repeats by removing only `Src/Shared` from every project but one. The per-file data shows more files counted by several projects:

| Counted by | Files | Lines to cover | Why |
|---|---|---|---|
| all 11 projects | AdminPortal `wwwroot/js/*.js` (11 files) and `build/New-ConfigVaultEncryptionCertificate.ps1` | 319 | the scanner analyzes the whole repository for JavaScript and PowerShell |
| communications, onboarding, goals (and accounts) | `Src/Budget/Andor.Accounts.Domain` | 1,603 | the shared test library `Andor.TestsUtil` referenced the Accounts domain, so every module whose tests use it built and analyzed that code without running it. Fixed in #29: `Andor.TestsUtil` now references `Andor.Foundation.Domain`, the only part it uses |
| 8 to 9 projects | `Src/Administrations/Configurations` (vault client), `Src/Administrations/Aspire` (service defaults) | 30 to 70 per project | every service references them |
| users-identity | AdminPortal `.razor` (SharedUi) | 308 | Identity references the shared sign-in UI |

Taking each file once, with the best coverage any project measured for it (a lower bound: the union of the module test runs can only cover more):

| View | Files | Lines to cover | Covered | Coverage | Lines to add for 90% |
|---|---|---|---|---|---|
| Sum of the 11 projects (what Sonar shows) | | 33,123 | 13,097 | 39.5% | 16,719 (90% in each project) |
| Each file once | 653 | **16,708** | **10,986** | **65.8%** | **4,052** |

This replaces the "~25,335 lines, ~44%, ~11,650 lines to add" estimate in `baseline.md`, which only removed the `Src/Shared` repeats.

What is still uncovered, each file once (5,722 lines):

| Kind | Lines to cover | Uncovered |
|---|---|---|
| C# (not migrations, not `Program.cs`) | 14,814 | 3,990 |
| EF Core migrations | 996 | 992 |
| `.razor` / `.cshtml` | 280 | 280 |
| JavaScript (AdminPortal `wwwroot`) and PowerShell (`build/`) | 319 | 319 |
| `Program.cs` | 299 | 141 |

## 2. Exclusions: proposal only, nothing applied

No exclusion is applied without the owner's approval. Without any, 90% means covering 4,052 of the 4,411 uncovered lines that tests can reach at all (92% of them), since migrations, JavaScript and the PowerShell script cannot be covered by the .NET test suites. Effect of each candidate on the total (each file once):

| Exclusion | Lines to cover | Coverage now | Lines to add for 90% |
|---|---|---|---|
| none | 16,708 | 65.8% | 4,052 |
| E1: `**/Migrations/**` | 15,712 | 69.9% | 3,159 |
| E2: `**/wwwroot/**/*.js`, `build/**` | 16,389 | 67.0% | 3,765 |
| **E1 + E2 (recommended)** | **15,393** | **71.3%** | **2,872** |
| E1 + E2 + E3: `**/Program.cs` | 15,094 | 71.7% | 2,761 |
| E1 + E2 + E3 + E4: `**/*.razor`, `**/*.cshtml` | 14,814 | 73.1% | 2,509 |

Recommendation: E1 and E2 (`sonar.coverage.exclusions`). Migrations are generated schema scripts and the JS/PowerShell files are not .NET code. Keep `Program.cs` and the Razor UI in: the component tests already start most services, and the Razor screens can be tested with bUnit if the owner wants the AdminPortal covered (otherwise E4).

## 3. Per project: scoping

Even at 100% of its own code a project stays far from 90% while it counts code its tests never run. Today, split by origin:

| Project | Own code (no migrations) to cover / uncovered | Own coverage | `Src/Shared` | Other modules' code | JS + PS1 | Sonar total |
|---|---|---|---|---|---|---|
| accounts | 7,019 / 1,326 | 81% | 907 at 72% | 69 | 319 | 73.2% |
| subscriptions | 1,329 / 206 | 84% | 880 at 28% | 69 | 319 | 52.3% |
| chat | 731 / 141 | 81% | 880 at 20% | 69 | 319 | 39.5% |
| communications | 1,618 / 391 | 76% | 907 at 35% | 1,672 at 2% | 319 | 33.4% |
| onboarding | 434 / 159 | 63% | 907 at 50% | 1,732 at 2% | 319 | 22.5% |
| users-identity | 1,759 / 862 | 51% | 784 at 29% | 338 at 0% | 319 | 33.5% |
| configurations | 694 / 379 | 45% | 812 at 32% | 35 | 319 | 30.1% |
| investments | 252 / 142 | 44% | 879 at 18% | 69 | 319 | 19.7% |
| user-service | 288 / 240 | 17% | 915 at 11% | 65 | 319 | 9.1% |
| goals | 24 / 24 | 0% | 743 at 1% | 1,638 at 0% | 319 | 0.3% |
| tasks | 11 / 11 | 0% | 89 at 8% | 0 | 319 | 1.7% |

After the `Andor.TestsUtil` fix, communications, onboarding and goals no longer count the Accounts domain. The table above is the state before it. Getting each of the 11 projects to 90% as they were scoped would mean about 16,700 more lines. Most of that is the same `Src/Shared` and Accounts code covered again by every module's tests (for example, goals would need tests running the whole Accounts domain).

Options for the owner, in the order recommended:
1. **Scope each Sonar project to its module** (`sonar.inclusions` / `sonar.coverage.exclusions` per entry of `ci-matrix.json`), with `Src/Shared` measured once: in the accounts project, which already runs the shared test projects. Per-project numbers then match the "own coverage" column. The total does not change.
2. Keep the projects as they are and add the shared test projects (`Andor.Foundation.Domain.Tests`, `Andor.Foundation.Infrastructure.Tests`) to every matrix module. That raises each project's `Src/Shared` figure but not the other modules' code, so goals, communications and onboarding still cannot reach 90%.
3. Keep everything as it is and track only the total.

## 4. Goals and Tasks at 0%

The cause is found:
- Their test projects hold a single placeholder test (`PlaceholderTests.cs`, `UnitTest1.cs`) that runs no module code.
- The modules themselves are almost empty: Goals has 24 lines to cover in `Src/Goals` plus `Program.cs`, and Tasks has 11.
- The goals project's 2,724 lines are mostly the Accounts domain (1,603), `Src/Shared` (743) and JS/PS1 (319).

Wave 11 replaces the placeholders with real tests of their own code. The project figure only moves with scoping (option 1).

## 5. Waves

One wave per module, each on its own branch from `origin/main` (`test/coverage-<module>`) and its own PR, never merged by the agent. The waves follow the priority asked for: business rules first, then handlers/actors, validators, budget, card invoice, permissions, entitlements and currency conversion. Lines are Sonar lines, each file once. "Own coverage at the end" leaves out migrations.

| Wave | Module (Sonar project) | Uncovered own lines now | Lines to cover | Main targets and test type | Own coverage now → end |
|---|---|---|---|---|---|
| 1 | Accounts (accounts) | 1,326 | ~950 | Domain: `Account` (classification, movements, history), `FinancialMovement`, `CashFlow`, card invoice. Application: `AccountQueriesService`, `AiDraftService`, `MovementImportService`, `AccountHistoryService`. Infrastructure: `BaseTemplateBuilder`, attachments, history queries. Service: the Service Bus consumers (`CashFlowProjectionConsumer`, `EntitlementsSyncConsumer`, `AccountCreatedConsumer`). RestApi controllers. Domain, infrastructure and component tests. | 81% → ~95% |
| 2 | Subscriptions (subscriptions) | 206 | ~150 | `BillingService`, the actors, `StripePaymentProvider` against a fake Stripe HTTP handler (no network). Component and infrastructure tests. | 84% → ~96% |
| 3 | Shared (all projects) | 236 | ~180 | `QueryHelper`, `OutboxDispatcher`, `MessageSenderInterface`, `Entity`, `Month`/`Year`, result types, `ErrorCodeConverter`, JWT claims. Tests in the existing `Tests/Common` projects. Changes the figure of every project that runs them. | 74% → ~94% |
| 4 | Identity (users-identity) | 862 | ~600 | `ExternalProvidersAdministrationController`, `UsersAdministrationController`, `AccountAuthentication`, `UsersQuery`, `ExternalProviders`, `AccountController` (Service), `IdentityProvisioningConsumer`. Component tests with the existing Identity test host. | 51% → ~85% |
| 5 | Communications (communications) | 391 | ~320 | `NotificationType` and drafts, `NotificationTypeCommandsService`, `NotificationTypeActor`, `NotificationDispatcher`, `RecipientSyncConsumer`, `SMTP` with a fake transport. Domain, infrastructure and component tests. | 76% → ~96% |
| 6 | Configurations (configurations) | 379 | ~280 | `VaultRepository`, `VaultProvisioningService`, `VaultManagementService`, `ConfigVaultExtensions`, `VaultReaderAuthenticationHandler`, vault controllers. Component tests. | 45% → ~86% |
| 7 | Onboarding (onboarding) | 159 | ~130 | The three Service Bus consumers and `SignupRequest`. Component and domain tests. | 63% → ~93% |
| 8 | Users (user-service) | 240 | ~190 | `UserCommandsService`, `UserProvisioningRequestedConsumer`, `UsersController`, `User`/`UserValidator`, the repository. A component test project may be needed: today there is only a domain test project. | 17% → ~83% |
| 9 | Chat (chat) | 141 | ~100 | `AccountsGateway` against a fake HTTP handler, `AccountsEventsConsumer`, `ChatService`. Component tests. | 81% → ~94% |
| 10 | Assets (investments) | 142 | ~120 | `Ticker`, `Movement`, the ids, `AreaActor`, `CommandsAreaRepository`. Domain and component tests. | 44% → ~91% |
| 11 | Goals and Tasks (goals, tasks) | 35 | ~30 | Replace the placeholder tests with tests of their domain/service code. | 0% → ~85% |
| | **Total** | | **~3,050** | | |

AdminPortal (`.razor` 280 lines and SharedUi C# 28) has no wave. It needs bUnit (a new test dependency) or exclusion E4: the owner decides.

Expected result, each file once:

| Scenario | Coverage after the waves |
|---|---|
| Exclusions E1 + E2 approved | about **91%** (14,032 of 15,393) |
| No exclusion | about **84%** (14,036 of 16,708); 90% is then not reachable without covering almost every reachable line, including the Razor UI and every `Program.cs` |

Per project: with scoping (option 1), each project ends near its "own coverage at the end" column. Without scoping, the Sonar figures of goals, communications and onboarding stay well below 90% whatever their own tests do.

## 6. Rules for every wave

- xUnit v3, Moq, FluentAssertions, one fixture per aggregate, one file per behavior, `Andor.TestsUtil`.
- Deterministic: no real clock, network or test-order dependency. Fakes for HTTP (Stripe, Accounts gateway), SMTP and Service Bus.
- Every test checks an observable business result. No test without an assertion or written only to touch lines.
- Production code changes only when needed to test (for example, extracting a consumer's message handling), listed in the PR. A real bug found is written in the PR and reported, not fixed silently.
- Each PR: the module suite with coverage locally, `gh pr checks --watch`, then the Quality Gate and the PR coverage confirmed through the Sonar MCP. Branch coverage of `main` only changes after a merge, so no wave claims the goal before that.
- New test projects must be added to `.github/ci-matrix.json`, or Sonar does not see them.

## 7. Decisions for the owner

1. Exclusions E1 (migrations) and E2 (JS and PowerShell). Recommended: both. E3 (`Program.cs`) and E4 (Razor): not recommended, unless the AdminPortal is out of scope.
2. Per-project scoping (option 1 in section 3). Recommended.
3. AdminPortal: bUnit tests or exclusion E4.
4. Order of the waves (section 5). Until a decision, the agent follows the order in the table, without exclusions or scoping. Those need the owner's approval, so the waves are planned to be worth it either way.

### Decisions taken (2026-12-06)

1. **E1 and E2 are approved.** `sonar.coverage.exclusions` = `**/Migrations/**`, `**/wwwroot/**/*.js`, `build/**`, `**/*.ps1`, set in `.github/workflows/build.yml` for every entry. E3 and E4 are not applied.
2. **Per-project scoping, excluding only the shared code.**
   - Every module entry in `ci-matrix.json` sets `sonarExclusions: "**/Src/Shared/**"`.
   - A new `shared` entry (Sonar project `adas-it_andor-shared`) builds `Andor.Shared.slnf`, which contains all of `Src/Shared` plus the `Tests/Common` test projects, and runs those test projects. It has no image.
   - The module entries no longer run the `Tests/Common` test projects.
   - `Tests/Common/` and `Andor.Shared.slnf` join the matrix `shared` list, so a change there still builds every module.
   - `Andor.TestsUtil` already references `Andor.Foundation.Domain` instead of the Accounts domain (#29).
3. **AdminPortal: bUnit tests** (a follow-up PR).
