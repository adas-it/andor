# Claude connector (MCP)

Lareo offers a remote [MCP](https://modelcontextprotocol.io) server so a person can add Lareo as a custom connector in
Claude and ask about their budget accounts there, fix their movements and record documents. It shows and changes only what the app
already lets that person see and change.

## What Claude can do

The server lives in the Accounts service at `/mcp` (Streamable HTTP, stateless). Through the gateway it is
`https://<gateway>/accounts/mcp`. Its tools reuse the queries of [Larito's chat](assistant.md):

| Tool | What it returns |
|---|---|
| `list_accounts` | The accounts the person is a member of: id, name, currency, member count and the person's role. |
| `get_month_overview` | Balance, spending, key figures, spending by category, the month's budget (when the person may see budgets, including `fromSaved` so actual is compared against `planned + fromSaved`) and the open card bills. |
| `list_movements` | A month's movements, newest first, 50 per page, filtered by type, category, status or name. |
| `get_budget_vs_actual` | A year's budget against what was realized, including `openingReserve` and `fromSaved` (for long-interval / opening-reserve expense lines, compare actual against `planned + fromSaved`; in the year total only `openingReserve` adds). Needs the permission to see budgets. |
| `list_categories` | The subcategories in use, with their category, type and id. |
| `set_movement_category` | Moves up to 50 movements to another subcategory of the same type. |
| `update_movement` | Changes the date, value, name or description of one movement. |
| `submit_document_reading` | Takes what a bill, receipt or payslip says, as JSON, and answers with the movements it would create, or what is missing. |
| `create_movements` | Saves the movements of that proposal, once. |
| `list_document_rules` | The account's [rules about documents](assistant.md#rules-about-documents-laritos-memory). |
| `save_document_rule` / `delete_document_rule` | Keeps or forgets one of those rules, for every member. |

Every tool but `list_accounts` takes an `account_id`. Before any read, the tool checks that the person may see the account's
movements (`transactions.view`). An account that doesn't exist and one the person can't see give the same answer,
`{"error":"not_found_or_no_access"}`.

### Changes

`set_movement_category` and `update_movement` need the `lareo.mcp.write` scope and `transactions.edit` in the account.
They go through the same command as an edit in the app (card bills, cashback, installments and the history window follow
the same rules) and the history says they came from Claude. Refused: transfers, fees, purchases paid with more than one
method, the value or categories of a movement split in categories, and a category of another type. No movement is deleted,
and attachments and the category list are managed in the app.

### Documents

The person gives the file to Claude, which reads it once and sends only its content (`DocumentContent`). The file never
reaches Lareo, no AI call is made here and no credits are used. The account's rules and history build the proposal, exactly as
in Larito's chat, and Claude calls `create_movements` after the person confirms. Creating needs `transactions.create`; the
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
   - redirect URIs on the allowlist (`Mcp:RedirectUris`, by default Claude's `https://claude.ai/api/mcp/auth_callback`
     and `https://claude.com/api/mcp/auth_callback`);
   - clients that can use the authorization code. Identity registers the authorization code and refresh token grants
     whatever else is asked (RFC 7591 lets the server narrow the metadata) and returns them.

   A refused registration is logged as a warning with what the client asked.

   Registration is anonymous, so it is rate limited for all callers together (`Mcp:RegistrationPermitLimit` per
   `Mcp:RegistrationWindowMinutes`).
5. The person signs in to Lareo as usual and sees a **consent screen**. It names the client and says what it can read,
   that the data goes to it, and how to end the connection. The screen is in Portuguese, English or Spanish, following
   the browser's language. A client registered by someone else can therefore never get a token without the person
   seeing who is asking. The authorization is kept, so the person is asked only once per client.

## The token

The MCP token is narrower than the app's token:

- It carries only `sub`, `name`, `email` and `tenant_id`. It has no groups or roles, so an administrator's connection has
  no administration rights. Groups are not added when the code is redeemed or when the token is refreshed.
- Its audience is `lareo-mcp`, plus the resource Claude asked for (RFC 8707, the MCP URL). Its scopes are `lareo.mcp`
  and `offline_access`, plus `lareo.mcp.write` when the person allowed changes.
- A shared OpenIddict validation handler (`McpTokens.RejectMcpTokensOutsideMcp`, used by every service and by Identity)
  refuses a token with the `lareo-mcp` audience on any path but `/mcp`. A token given to Claude opens nothing else.
- In turn, `/mcp` accepts only tokens that have both the audience and the scope. The app's own token gets a 403 there.

## Ending a connection

Identity lists a person's connections with `GET /api/account/mcp-connections`, called with the app token. It ends one
with `DELETE /api/account/mcp-connections/{id}`, which revokes the authorization and its tokens. Refreshing then fails.
An access token already issued expires on its own.

## Configuration per environment

| Service | Setting | Value |
|---|---|---|
| Accounts | `Mcp__PublicUrl` | The URL people paste in Claude: `https://<gateway>/accounts/mcp` |
| Identity | `Mcp__Resources__0` | The same URL. OpenIddict refuses resources it does not know (`invalid_target`). |
| Identity | `Mcp__RedirectUris__N` | Optional; Claude's callbacks by default. |

The gateway routes `/.well-known/oauth-protected-resource/accounts/mcp` to Accounts, and `/accounts/mcp` reaches Accounts
through the existing `/accounts` route.

## Connecting in Claude

In Claude, go to **Settings → Connectors → Add custom connector** and paste `https://<gateway>/accounts/mcp`. Leave the
OAuth client id and secret empty. Then sign in to Lareo and allow the connection.
