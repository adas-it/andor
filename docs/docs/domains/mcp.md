# AI assistants connector (MCP)

Lemven offers a remote [MCP](https://modelcontextprotocol.io) server so a person can add Lemven as a custom connector in
Claude, ChatGPT, Google Antigravity, VS Code, Cursor, Claude Code, Gemini CLI or any other OAuth 2.1 MCP client, and ask about their budget
accounts, fix movements, record documents and plan (tasks, assets, projects, investments, repetition and budget). It shows
and changes only what the app already lets that person see and change.

## What connected assistants can do

The server lives in the Accounts service at `/mcp` (Streamable HTTP, stateless). Through the gateway it is
`https://api.lemven.com/accounts/mcp`. Its tools reuse the queries of [Lemi's chat](assistant.md):

| Tool | What it returns |
|---|---|
| `list_accounts` | The accounts the person is a member of: id, name, currency, member count and the person's role. |
| `get_month_overview` | Balance, spending, key figures, spending by category, the month's budget (when the person may see budgets, including `fromSaved` so actual is compared against `planned + fromSaved`) and the open card bills. |
| `list_movements` | A month's movements, newest first, 50 per page, filtered by type, category, status or name (including split lines, discount/cashback, card credit and recurrence info). |
| `get_budget_vs_actual` | A year's budget against what was realized, including `openingReserve` and `fromSaved` (for long-interval / opening-reserve expense lines, compare actual against `planned + fromSaved`; in the year total only `openingReserve` adds). Needs the permission to see budgets. |
| `list_categories` | The subcategories in use, with their category, type and id. |
| `set_movement_category` | Moves up to 50 movements to another subcategory of the same type. |
| `update_movement` | Changes the date, value, name, description, split lines, or discount/cashback of one movement (optionally applying to future occurrences of a recurring movement). |
| `submit_document_reading` | Takes what a bill, receipt or payslip says, as JSON, and answers with the movements it would create, or what is missing. |
| `create_movements` | Saves the movements of that proposal, once. |
| `list_document_rules` | The account's [rules about documents](assistant.md#rules-about-documents-lemis-memory). |
| `save_document_rule` / `delete_document_rule` | Keeps or forgets one of those rules, for every member. |
| `list_tasks` | Tasks with due date, expected cost, repetition, reminder, subject and the state of their movement; up to 200. |
| `list_investments` / `get_investment` | The broker accounts (balance, yield, parts by purpose); one of them with its holdings and yearly results. |
| `get_tax_summary` | The year's sales and dividends arranged for Portugal's IRS, with totals and warnings, up to 200 rows of each per broker. It says it is not official. |
| `list_assets` | Houses, vehicles, people, pets, investments: value, debt and the year's spending. |
| `list_projects` / `get_project` | Projects and goals with progress and costs; one of them with its movements. |
| `list_repeating_payments` | The year's repeating expenses: rule, amount per month to set aside and payments. |
| `create_task` / `complete_task` | Creates a task, with its planned movement when it has a cost; completes or pays one. |
| `create_asset` / `update_asset_value` | Creates an asset; records what one is worth (the balance, for an investment). |
| `create_project` | Creates a project or a goal. |
| `set_movement_repeat` | Makes a movement repeat, changes its rule from there on, or stops it. |
| `set_budget_line` | Changes the planned amount of some months, or what was already set aside, for one subcategory. |

Every tool but `list_accounts` takes an `account_id`. Before any read, the tool checks that the person may see the account's
movements (`transactions.view`). An account that doesn't exist and one the person can't see give the same answer,
`{"error":"not_found_or_no_access"}`.

### Changes

`set_movement_category` and `update_movement` need the `lemven.mcp.write` scope and `transactions.edit` in the account.
They go through the same command as an edit in the app (card bills, cashback, installments, recurrences and the history
window follow the same rules) and the history says they came from Claude. `update_movement` can also edit the `lines` of
a split movement, add/update/remove a `discount` or `cashback` (`remove_discount: true`), and set `apply_to_future: true`
to propagate changes (including cashback) to future planned occurrences of a recurring movement. Refused: transfers, fees,
cashback credit children, purchases paid with more than one method, changing only `value` or `subcategory_id` on a split
movement without `lines`, and a category of another type. No movement is deleted, and attachments and the category list
are managed in the app.

### What is planned

The tools from `list_tasks` on need the `lemven.mcp.planning` scope, which the consent screen names. A connection made before
it existed gets `connection_without_planning`: the person removes the connector and adds it again. Reading needs
`budgets.view`, and changing needs `budgets.edit` and the write scope, as in the app; `list_repeating_payments` also needs
`transactions.view`, and `set_movement_repeat` needs `transactions.edit` instead.

- Nothing is deleted on request, but **a new repetition rule replaces the planned movements after that one, and stopping it
  removes the ones nobody edited**, exactly as in the app. The tool tells Claude to say so before it changes anything.
- `set_movement_repeat` refuses transfers, installments, bill payments and the others that are edited only in the app.
- `set_budget_line` sends the whole year back with one line changed. The version refuses a save made in between.
- A change that got no answer is reported as `no_answer` (it may have been saved) and is never sent twice.
- `create_task` can set a reminder (time, days before, IANA zone, text). It goes to the person who allowed the connection.
  Changing the reminder of an existing task is done in the app.
- Out for now: deleting, attachments, transfers to an investment, and importing broker files.

Tasks, assets and goals live in other services. Accounts calls them with the person's token (`PlanningModules`), and they
check the access to the account themselves. For that, the endpoints that the tools use are marked `[AllowMcpToken]`; see
[the token](#the-token).

### Documents

The person gives the file to Claude, which reads it once and sends only its content (`DocumentContent`). The file never
reaches Lemven, no AI call is made here and no credits are used. The account's rules and history build the proposal, exactly as
in Lemi's chat, and Claude calls `create_movements` after the person confirms. Creating needs `transactions.create`; the
rules need `transactions.edit`; both need the write scope. The proposal id is the idempotency key, so a repeated call
creates nothing new.

A connection made before changes existed only reads. The person removes the connector in Claude, adds it again and
allows the new consent.

## No shared client secret

Claude registers itself through Dynamic Client Registration (RFC 7591). Nobody hands out a client id or secret:

1. Claude calls `/mcp` without a token. The 401 carries
   `WWW-Authenticate: Bearer resource_metadata="https://<gateway>/.well-known/oauth-protected-resource/accounts/mcp"`.
2. That protected resource metadata (RFC 9728) names Identity as the authorization server.
3. Identity's metadata (`/.well-known/oauth-authorization-server`, also in `openid-configuration`) gives
   `registration_endpoint` = `/connect/register`.
4. Claude registers itself and Identity creates `mcp-<guid>`, with PKCE required either way:
   - with `token_endpoint_auth_method` `none`, a public client;
   - with `client_secret_post` or `client_secret_basic`, a confidential client. Identity makes a random secret for that
     registration alone and returns it once. That is what Claude does, since the metadata advertises these methods.

   No secret is ever shared between clients or handed to people. Registration accepts only:
   - redirect URIs on the allowlist (`Mcp:RedirectUris`, by default Claude, ChatGPT, VS Code Web, Cursor and Google Antigravity),
     ChatGPT's per-connection callback prefix (`Mcp:RedirectUriPrefixes`: `https://chatgpt.com/connector/oauth/`),
     and RFC 8252 loopback callbacks (`http://127.0.0.1` / `http://localhost` when `Mcp:AllowLoopbackRedirects` is
     enabled, for Claude Code, VS Code, Cursor Desktop, Gemini CLI and Windsurf);
   - clients that can use the authorization code. Identity registers the authorization code and refresh token grants
     whatever else is asked (RFC 7591 lets the server narrow the metadata) and returns them.

   A refused registration is logged as a warning with what the client asked.

   Registration is anonymous, so it is rate limited for all callers together (`Mcp:RegistrationPermitLimit` per
   `Mcp:RegistrationWindowMinutes`).
5. The person signs in to Lemven as usual and sees a **consent screen**. It names the client and says what it can read,
   that the data goes to it, and how to end the connection. The screen is in Portuguese, English or Spanish, following
   the browser's language. A client registered by someone else can therefore never get a token without the person
   seeing who is asking. The authorization is kept, so the person is asked only once per client.

## The token

The MCP token is narrower than the app's token:

- It carries only `sub`, `name`, `email` and `tenant_id`. It has no groups or roles, so an administrator's connection has
  no administration rights. Groups are not added when the code is redeemed or when the token is refreshed.
- Its audience is `lemven-mcp`, plus the resource Claude asked for (RFC 8707, the MCP URL). Its scopes are `lemven.mcp`
  and `offline_access`, plus `lemven.mcp.write` when the person allowed changes and `lemven.mcp.planning` when they allowed
  what is planned.
- A shared OpenIddict validation handler (`McpTokens.RejectMcpTokensOutsideMcp`, used by every service and by Identity)
  refuses a token with the `lemven-mcp` audience on any path but `/mcp` and the few endpoints marked `[AllowMcpToken]`.
  These also ask for `lemven.mcp.planning`, and for `lemven.mcp.write` when they change something. Whoever holds the token can
  call them directly, so mark only what a tool uses, never a delete. `McpTokenTests` of each service lists them.
- In turn, `/mcp` accepts only tokens that have both the audience and the scope. The app's own token gets a 403 there.

## Ending a connection

Identity lists a person's connections with `GET /api/account/mcp-connections`, called with the app token. It ends one
with `DELETE /api/account/mcp-connections/{id}`, which revokes the authorization and its tokens. Refreshing then fails.
An access token already issued expires on its own.

## Configuration per environment

| Service | Setting | Value |
|---|---|---|
| Accounts | `Mcp__PublicUrl` | The URL people paste in their AI assistant: `https://api.lemven.com/accounts/mcp` |
| Accounts | `Tasks__BaseUrl`, `Assets__BaseUrl`, `Goals__BaseUrl` | Optional. Without them, the gateway of `Mcp__PublicUrl` (`/tasks`, `/assets`, `/goals`); locally, the names in Aspire. |
| Identity | `Mcp__Resources__0` | The same URL (`https://api.lemven.com/accounts/mcp`). OpenIddict refuses resources it does not know (`invalid_target`). |
| Identity | `Mcp__RedirectUris__N` | Optional; Claude, ChatGPT, VS Code, Cursor and Google Antigravity callbacks by default (plus loopback when `Mcp__AllowLoopbackRedirects=true`). |

The gateway routes both `/.well-known/oauth-protected-resource` and `/.well-known/oauth-protected-resource/accounts/mcp`
to Accounts, and `/accounts/mcp` reaches Accounts through the existing `/accounts` route.

## Connecting in an AI assistant

- **Claude**: open **Settings → Connectors → Add custom connector**, paste `https://api.lemven.com/accounts/mcp`, leave client ID and secret empty, sign in to Lemven and allow the connection.
- **ChatGPT**: open **Settings → Connectors / Apps → Add custom MCP**, paste `https://api.lemven.com/accounts/mcp`, sign in to Lemven and allow the connection.
- **Google Antigravity / VS Code / Cursor / Claude Code / Gemini CLI**: add a remote HTTP MCP server pointing to `https://api.lemven.com/accounts/mcp`; OAuth 2.1 with PKCE and Dynamic Client Registration runs automatically.
