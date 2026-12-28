# Planning v2 · backend

Backend part of the handoff of Assets, Projects, Investments, Tasks and chat by subject. **Nothing here is implemented.** Based on `main` of 28 Dec 2026 (`172fe92`).

The complete handoff (acceptance criteria in full, screens, prints, texts, prototype) is in the private repository kenobi:
<https://github.com/adas-it/kenobi/tree/main/specs/planejamento-v2> (before its pull request is merged: branch `claude/planning-v2-handoff`).

| File | What |
|---|---|
| `04-backend.md` | Bugs to fix, entities, rules with examples, endpoints, events, permissions, migration, tests. **This copy is the reference**; kenobi has the same file |
| `05-plan-backend.md` | What andor delivers in each phase, and the criteria it must make possible |
| `reviews/` | Code reviews of the backend |

`07-templates.md`, `06-open-questions.md` (the `Q-xx`) and the criteria (`CA-xx`) mentioned in these files are in kenobi.
How to work, agents and limits: `GEMINI.md` in the root.

## Principles

1. Lareo is not a bank: warn (`Warnings` in the answer) and recalculate instead of blocking.
2. A cost is one record: the task and its movement. It never counts twice.
3. Money set aside, parts and holdings explain money; they never create or move it.
4. What was paid stays when the asset or project is deleted.
5. andor goes to production before kenobi in every phase, so contracts only grow until phase 7.
6. This repository is public: only fictitious data, no secrets, no template code, no prints.
