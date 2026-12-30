# Recorded answers of the AI

Each file is what the real AI answered to one test, with a fingerprint of the request. The tests of the category `External`
use these answers by default: no key, no network, no cost, also in the pipeline.

**When to record again:** when a test says that its recording is out of date. It says what changed: `model`, `effort`,
`instructions` (the prompt), `answerFormat` (the JSON schema), `accountAndQuestion` (categories, methods and date of the test)
or `file`. A change in the rules of an account (`DocumentRules`) needs no recording: they are applied after the reading.

**How to record** (needs `ANTHROPIC_API_KEY`, in the environment or in the user secrets of this project):

```bash
LAREO_AI_REAL=1 dotnet test Tests/Budget/Andor.Accounts.ComponentTests --filter Category=External
```

PowerShell: `$env:LAREO_AI_REAL = "1"`, then the same `dotnet test`, then `Remove-Item Env:LAREO_AI_REAL`.

An answer is kept only when its test passes. Without `LAREO_AI_REAL` the real AI is never called, even with the key.

This repository is public: record only documents without personal data (`Fixtures/Receipts`, `Fixtures/Rules`,
`Fixtures/Statements`). The tests with
`Fixtures/Private/` never record; they run only with `LAREO_AI_REAL=1`.
