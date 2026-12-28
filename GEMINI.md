# GEMINI.md · andor

.NET 10 backend of Lareo, the family budget app: EF Core, Akka.NET, Aspire, Service Bus with Outbox. The frontend is `kenobi` (separate and private repository).

**This repository is public.** No secrets, no real data, no prints, no code of the paid Berry template, no text copied from private files.

**Read `CLAUDE.md` first** (and `Src/Budget/CLAUDE.md` for the Accounts module): layout, layers and conventions apply to you. Decisions are in `docs/docs/architecture/adr/`. `CLAUDE.md` still calls Assets, Goals and Tasks placeholders: they are implemented; read their code.

## Checks

```bash
dotnet build Andor.slnx
dotnet test Tests/Tasks/Andor.Tasks.ComponentTests                 # the projects of the modules you touched
dotnet test Andor.slnx                                             # before the phase ends; some need Docker
dotnet run --project Src/Administrations/Aspire/Andor.AppHost/Andor.AppHost.csproj   # everything, locally
```

All must pass before a phase ends. A check that was not run is reported as "not run", never as passed.

## Rules most easily forgotten

- Review with `.github/skills/pre-commit-code-review/SKILL.md`: layers, isolation of data between accounts, permissions.
- `AccountId` in every query; an id of another account answers "not found".
- Background jobs call the application layer, never a repository.
- Events go through the Outbox; handlers accept the same event twice; the consumer has its own types.
- Text columns with personal data are encrypted (see `Src/Budget/CLAUDE.md`).
- Contracts only grow until phase 7: kenobi in production and the mobile app use them.
- A new package version goes in `Directory.Packages.props`.

## Never

- Merge, push to `main`, force-push or approve a pull request. Merging to `main` publishes to production, and only Lucas does it.
- Delete data, or write a migration that does. Disable, skip or weaken a test.
- Create or change cloud resources, secrets or settings of the repository.
- Put secrets, tokens or real data of people in code, logs, tests, reviews or prints. This repository is public.
- Block the person where a warning is enough: Lareo is not a bank.

## Planning v2: the flow

The work is described in `specs/planejamento-v2/` of kenobi (start with `README.md`) and, for the backend, in the same folder here. You, the **main agent**, coordinate; you do not write the feature or approve it yourself.
The agents cannot call each other: call one, read its result, call the next.

| Agent | Does | Writes code of the feature? |
|---|---|---|
| `tech-lead` | Before: components, contracts and plan of the phase. After: code review of both repositories | no |
| `dev-fullcycle` | Backend, frontend, migration, translations, tests | yes |
| `ux-expert` | Compares the running screens with the prints | no |
| `po` | Checks each criterion with evidence | no |

For each phase of `05-plan.md` (and each part, a and b), in order:

1. `tech-lead` specifies → `reviews/phase-<n>/plan.md`. If it has a `QUESTION FOR LUCAS` that blocks, ask him.
2. `dev-fullcycle` implements and tests, andor first.
3. `tech-lead` reviews the code.
4. `ux-expert` reviews the screens. A phase without any change of screen skips this step, and the review says so.
5. `po` checks the criteria.
6. Someone rejected: back to `dev-fullcycle` with the complete list. Then repeat **from step 3**, because a correction can break what was approved: the three approvals must be for the same commit.
7. **Three rounds** rejected for the same point: stop and ask Lucas, with the point, what was tried and your recommendation. Do not lower the criterion.
8. All approved, and types, lint, tests and build passing in both repositories: tell Lucas that the pull requests are ready, in which order to merge, and which Azure resources to create before. Then **wait**: do not merge. The next phase starts after he has merged, from an updated `main`.

When you call an agent, always say: phase and part, round, branches, commit, and the file with the last review. It does not see this conversation.
Keep `specs/planejamento-v2/reviews/STATUS.md` in kenobi up to date (phase, round, step, links), so that the work can continue in another session.
If an agent stops because of time or turns, call it again with what is left; do not take it as approved.

### Tools

- **Antigravity** is what the documentation indicates for Gemini 4 Neon. Its agents are in `.agents/agents/` and only point to `.gemini/agents/`. Open the two repositories in the same workspace.
- **Gemini CLI**: agents in `.gemini/agents/`, called with `@tech-lead` and so on. Start it in kenobi with `gemini --include-directories ../andor`. Turns and time were raised there (`max_turns`, `timeout_mins`), because the default of 30 turns and 10 minutes is short; to change them without touching the file, use `agents.overrides.<name>.runConfig` in `.gemini/settings.json`.
- Documentation, read on 28 Dec 2026: [Gemini CLI subagents](https://geminicli.com/docs/core/subagents/), [Gemini CLI tools](https://geminicli.com/docs/reference/tools/), [Antigravity subagents](https://antigravity.google/docs/subagents/), [Antigravity rules](https://antigravity.google/docs/rules.md).
