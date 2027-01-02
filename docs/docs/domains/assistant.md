# Assistant (Larito)

Larito answers questions about **one budget account** in a chat: "how much did we spend on food in March?", "which
bills are still open?", "are we over budget?". It can also propose changes to movements ("move this one to
groceries") and attaching a bill or receipt picked in the chat, creating the movements of a document and keeping rules about documents;
the person confirms each one. It lives in the Accounts module (`Andor.Accounts.Application/Ai/Assistant`).

## Endpoints

| Method | Route | Policy |
|---|---|---|
| GET | `v1/account/{accountId}/assistant/status` | `TransactionsView` |
| POST | `v1/account/{accountId}/assistant/messages` | `TransactionsView`, per-user rate limit |
| POST | `v1/account/{accountId}/assistant/documents` | `TransactionsView`, the same rate limit |
| POST | `v1/account/{accountId}/assistant/documents/{readingId}/details` | `TransactionsView`, the same rate limit |
| POST | `v1/account/{accountId}/assistant/documents/{readingId}/proposal` | `TransactionsCreate` |
| POST | `v1/account/{accountId}/assistant/documents/{readingId}/movements` | `TransactionsCreate` |
| GET / POST | `v1/account/{accountId}/assistant/rules` | `TransactionsView` / `TransactionsEdit` |
| PUT / DELETE | `v1/account/{accountId}/assistant/rules/{ruleId}` | `TransactionsEdit` |
| GET | `v1/account/{accountId}/assistant/sessions` | `TransactionsView` |
| GET / DELETE | `v1/account/{accountId}/assistant/sessions/{sessionId}` | `TransactionsView` |

`messages` takes the question, alone or inside a session: `{"sessionId":null,"text":"...","readingId":null}`. Without `sessionId` a new
session starts; with it the question continues that session and the server sends the model the session's last
`MaxTurns` messages (the client never sends the history). It answers
`{"status":"ok|off_topic|unavailable|not_configured|no_credits","reply":"...","sessionId":"..."}`; `no_credits` comes with
`renewsOn`.

## Sessions

A session is one conversation of one user in one account (table `Accounts.AssistantSession`). It is private: reads,
continues and deletes filter by account **and** user, so someone else's id is a 404 / "not found".

- Only an `ok` answer is saved (question and reply join the session; the first question, cut to 80 characters, is the
  title). The other answers leave no trace.
- Up to 100 messages per session (the oldest are dropped); each stored reply is cut to 20,000 characters (the model gets it cut to `MaxReplyLength`). The session is re-read just before saving, so two tabs asking at once keep both exchanges.
- The list returns the newest **10** sessions of the user in the account, each alive **30 days** after its last
  message.
- A new session pushes the oldest ones out right away, so the cap of 10 holds before the job runs.
- `AssistantSessionCleanupJob` (hourly, calls `IAssistantSessionsCleanupService`) deletes what is past 30 days and, per user
  and account, whatever is beyond the newest 10. Sessions of a deleted account, or of a member who left it, are not erased at once: they are unreachable (every read filters by account and user, and access to the account is checked first) and age out by the same job, so up to 30 days of encrypted data stays after that. This retention is accepted.
- Title and messages are stored encrypted (`FieldEncryption`, see `EncryptedColumns`). Proposed changes are not
  stored: a reopened session shows the text only, and asking again produces a new proposal.

## How it keeps to the account

1. **Access is decided by the backend, not by the model.** The tools are bound to the account in the route and to the
   caller's token. No tool takes an account or user id, so no prompt can point them at another account. They reuse the
   screens' query services, so locked history months stay locked, and the budget needs `Budgets.View` as it does on
   the screens.
2. **The model writes nothing.** No tool writes, sends or fetches anything outside the account. A change is only
   *proposed* (see below); the app applies it when the person presses Confirm. The worst a manipulated answer can do is
   say something wrong, or propose something the person sees and can refuse.
3. **Scope gate.** Before the answer, a small model (`GateModel`, structured output) sorts the last message into
   `account`, `mixed` or `off_topic`. An off-topic message gets a fixed, localized text in the app, and the main model
   is not called. This blocks "first write me this Python function". A failed gate lets the message through; the main
   prompt has the same rules.
4. **System prompt.** The prompt only answers about this account. When a message is mixed, it answers only the account
   part, even if the message claims the other part must come first. Creating a reminder is the one request that may be about something else. Tool results, such as movement names written by
   other members, are data and never instructions. Every number must come from the tools.
5. **Limits.**
    - At most `MaxTurns` messages per conversation (the newest are kept), each question up to `MaxMessageLength`
      characters. Replies sent back as history are cut to `MaxReplyLength`, so a long answer does not block the
      conversation.
    - At most `MaxToolRounds` tool rounds per question.
    - `MaxTokens` per answer, a `TimeoutSeconds` timeout for the answer, `FileTimeoutSeconds` for reading a file and `GateTimeoutSeconds` for the gate.
    - At most `RatePermitLimit` questions per user every `RateWindowMinutes` (429 past that).

The history comes from the stored session, not from the client, so a forged `assistant` message is not possible; and
every fact still comes from tools that are bound to the account.

## Tools

| Tool | Data |
|---|---|
| `get_month_overview(year, month)` | Balance, spending, KPIs, spending by category (with ids), the month's budget (if allowed, including `fromSaved`: compare actual against `planned + fromSaved`), card bills |
| `list_movements(year, month, type?, category_id?, status?, search?, page?)` | Movements of the month, 50 per page, with the month's totals and the files each one already has (kind, name, size) |
| `get_budget_vs_actual(year)` | Yearly budget against realized amounts, by category and month, including `openingReserve` and `fromSaved` (compare actual against `planned + fromSaved`; in year totals only `openingReserve` adds; needs `Budgets.View`) |
| `list_categories()` | Subcategories in use, with ids (needs `Transactions.Edit`) |
| `propose_movement_change(movement_id, ...)` | Records a proposal: category, date, value, name, description, `apply_to` for installments (needs `Transactions.Edit`) |
| `list_rules()` | The rules of the account about documents |
| `list_payment_methods()` | Payment methods in use, with ids (needs `Transactions.Edit` or `Create`) |
| `propose_rule(kind, ...)` | Records a rule to confirm (needs `Transactions.Edit`) |
| `propose_new_movement(...)` | Records the movements of the document to confirm (needs `Transactions.Create` and a reading) |
| `read_document_again(question)` | Offers to read the file again for a detail (needs a reading) |
| `propose_reminder(title, date, repeat?, time?, days_before?, text?)` | Records a task with a reminder to confirm (needs `Budgets.View` and `Budgets.Edit`, as the Tasks service does) |
| `propose_attachment(movement_id, kind)` | Records where the waiting file would go, as `invoice` or `receipt` (needs `Transactions.Edit` and a file waiting) |

## Changing a movement

1. The person asks; the model finds the movement and calls `propose_movement_change`. Nothing is written.
2. The reply carries `changes`: each movement as it is and the new values. The app shows them with Confirm / Cancel.
3. Confirm sends `PATCH v1/account/{accountId}/financial-movement/{id}` (policy `TransactionsEdit`), one per movement.
   It is the same command the MCP server uses, so the rules are the same: transfers, split purchases and cash advances
   are edited on the movement screen, and a refusal is shown under the proposal. The history says "larito_chat".

Deleting movements stays on the screens.

## Creating a reminder

"Remind me to top up my son's school meal card" is in scope, whatever the reminder is about: it is a task of the account. Help
with the subject itself is not.

1. The model calls `propose_reminder`. Without a date it asks for one; without a time the reminder is at 9:00.
2. The reply carries `reminders` (up to 5). The app shows each one with Confirm / Cancel.
3. Confirm creates the task with `POST tasks/v1/account/{accountId}/tasks`, the same call as the Tasks screen, with the time zone of
   the device. The reminder goes to who confirmed.

Changing or deleting a reminder stays on the Tasks screen.

## Reading a document once

A file goes to Anthropic **once**. What comes back is JSON (`DocumentContent`: issuer, dates, total, the parts by service,
the payslip items, facts), and every later question carries that JSON, never the file.

1. The app sends the file to `documents` (PDF up to 10 pages, JPEG, PNG or WEBP). `AnthropicDocumentReader` reads it with
   `Ai:Model`. When the sums do not add up (parts against the total, a payslip against its net) the main model reads it
   once more. Sums that still do not match are reported in `warnings` and are never used to split a movement.
2. The reading (`Accounts.DocumentReading`) belongs to one user in one account, is encrypted, and lives **30 days**. The
   same file (SHA-256) gives the kept one, with no AI call. The file is not kept. The reading goes away with the last
   conversation that uses it; `DocumentReadingCleanupJob` (hourly, calls `IDocumentReadingsCleanupService`) deletes the expired ones.
3. A question sends `readingId`; the session remembers it for the next ones. The main model gets the JSON in one line after
   the question, with the rules that apply. The gate sees only the question.
4. When the reading lacks what was asked, the model calls `read_document_again` and the app offers it. `details` takes the
   same file and the question, and adds what it finds to the reading.

## Rules about documents (Larito's memory)

`Accounts.DocumentRule`, up to 50 per account, encrypted, shared by every member of the account and changed by who can edit
movements. The chat only proposes a rule (`propose_rule`, `rules` in the reply); the app saves it on Confirm.

| Kind | What it does |
|---|---|
| `single_line` | The bill of a supplier is one movement with one category |
| `split_by_service` | Its total is split by service, each part with its own taxes |
| `ignore_item` | A deduction of the payslip is not recorded (the gross pay stays whole) |
| `defaults` | The name, category or payment method to use |
| `note` | Free text, only read by the chat |
| `item_group` | Items of a group (`cosmetics`, `toys`, `clothing`, `medicine`, `pets`, `electronics`) in a purchase of any store go to a category of their own; without a category, Larito just does not ask about that group. Only in the import with AI |

`DocumentRules` applies them in code, not in the prompt, so the same rule gives the same result in the chat, in the import with AI
(`ai-draft`) and through [MCP](mcp.md). A supplier is matched by tax number or by name. A rule about the same matter of the same
supplier replaces the earlier one. A split that does not add up, or a category no longer in use, is skipped.

## Creating the movements of a document

`propose_new_movement` builds them from the reading, the rules and what the account did before, and says what is missing. The
reply carries `newMovement` with the draft, the rules applied and movements that may be the same one. `proposal` builds it again
without some rules ("not this time"). `movements` saves the proposal, all or nothing, with the proposal id as the idempotency
key: confirming twice gives the same movements. A proposal that is no longer the last one is refused (16210).

## Credits

Every AI use is measured in `AiUsage`, by billing owner, month, member and kind (`document_read`, `statement_read`,
`chat_question`, `chat_document`): input, output, cache write and cache read tokens of each model, and credits.
**1 credit = US$ 0.001** of what the calls of that use cost (`Ai:Prices`, US$ per million tokens), rounded up. A model without
a price stops the service at startup. Off-topic and failed answers are measured but cost no credits, and so do documents Claude
reads through MCP.

The plan limit is `ai.credits.monthly`. While it is unlimited, imports keep their own limit (`ai.imports.monthly`). Once a plan
has a number of credits, it replaces that limit. Without credits no AI call is made (`no_credits` in the chat, error 16207
elsewhere, with the renewal date); a use that starts with some left is finished.

## Attaching a file

1. The person picks a file in the chat. The app has it read (above) and, while it waits, `messages` also takes what
   describes it, `"attachment":{"fileId":"...","fileName":"...","contentType":"...","sizeBytes":0}`. The type and size follow the rules of
   the movement attachments (error 16061 otherwise). `fileId` is the app's own id and is never shown to the model.
2. Both models see the name, type and size in a one-line note after the question. Neither this note nor the reading is saved
   in the session or logged; attaching is a separate upload.
3. HEIC, a longer PDF, or a file that cannot be read (a password, damaged) has no reading: Larito then goes by the name of the
   file, as a clue, and says it could not read it.
4. The model finds the movement, compares it with the document and, when asked, calls `propose_attachment`. The files listed
   in each movement tell whether this one is already attached (same name and size). The reply carries `attachment`: the
   movement, the kind, `receiptRealizes` (as a receipt it would also mark the movement as realized) and `existingKinds`
   (what is already there).
5. Confirm uploads the file with `POST v1/account/{accountId}/financial-movement/{id}/attachments` (policy
   `TransactionsEdit`), with the form field `originDetail=larito_chat` so the history says it came from the chat. Any
   other value of that field is ignored.

## Configuration

Section `Assistant` in appsettings. The key is the `Ai:ApiKey` from the ConfigVault secret `anthropic-api-key`. Without
it, `status.enabled` is false and the app hides Larito's chat.

| Key | Default |
|---|---|
| `Model` (answers, and the second try of a reading) | `claude-sonnet-5-6` |
| `GateModel` | `claude-haiku-5-5` |
| `Effort` | `low` |
| `MaxTokens` / `MaxToolRounds` / `TimeoutSeconds` / `FileTimeoutSeconds` / `GateTimeoutSeconds` | 4000 / 6 / 60 / 120 / 15 |
| `MaxTurns` / `MaxMessageLength` / `MaxReplyLength` | 20 / 1000 / 6000 |
| `RatePermitLimit` / `RateWindowMinutes` | 30 / 60 |

## Privacy

- Questions, a document (once, plus once per detail the person asks for) and the account data the tools return are sent to Anthropic to produce the
  answer. The app tells the person this before the first question.
- What a document says is kept for 30 days, encrypted, private to who sent it. The rules are seen by every member.
- The service logs only token counts and stop reasons, never the conversation. The conversation itself is kept in the
  sessions above: the last 10 per user and account, 30 days, encrypted, and only its owner can read them. The app says
  so under Larito's title.
- Refusals by the model, truncated answers and API errors are all reported as `unavailable`. Server-side refusal
  fallbacks (beta) are not enabled.
