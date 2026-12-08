# Chat Domain

## Description

The Chat domain (project family `Andor.Chat.*`, folder `Src/Chat`) is the conversation of a budget **account**: the
"Geral" channel of all members and **topics** tied to one movement ("Pergunte sobre o gasto, não sobre a pessoa").
Specs: `specs/chat-conta/` (full screen `/chat`) and `specs/chat-painel/` (header panel).

It stores only chat data and **ids** of Accounts' data. Membership, role permissions, member names and movement facts
are read from Accounts at request time, with the caller's own token.

| Fact | Value |
|---|---|
| Deployable service | `chat-api` (Aspire), `Andor.Chat.Service` |
| Public route prefix (reverse proxy) | `/chat/*` (WebSocket passes through YARP) |
| SignalR hub | `/hubs/chat` (`/chat/hubs/chat` through the gateway), token in `access_token` |
| Actor system | `AndorChatSystem` (`ChatManagerActor` → one `ChatAccountActor` per account) |
| DB schema | `Chat` (outbox: `ChatOutbox`), context `ChatContext`, connection string `Chat` |
| Consumes | Accounts topic, subscription `chat-movement-changes` (`AccountFinancialMovementEditedDomainEvent`, `...RemovedDomainEvent`) |
| Publishes | Communications queue `request-notification` (through the Outbox) |

## Secrets (ConfigVault, service `chat`)

| Secret | Configuration key | Notes |
|---|---|---|
| `chat-database` | `ConnectionStrings:Chat` | |
| `chat-servicebus` | `ServiceBus:ConnectionString` | Own topic `andor-chat-events`, queue `request-notification`, listen on the Accounts topic subscription. |
| `chat-signalr` | `Azure:SignalR:ConnectionString` | Azure SignalR Service (`Endpoint=https://<name>.service.signalr.net;AccessKey=...;Version=1.0;`). **Empty = in-memory SignalR**: fine in development and with a single replica. With more than one replica, set it. |

The service logs `Chat realtime: Azure SignalR Service` or `in-memory SignalR` at startup.

## Domain model

| Entity | Notes |
|---|---|
| `ChatTopic` | `AccountId`, `MovementId`, `Status` (Open/Resolved), `ResolvedBy/At`, `LastMessageAt`, `ReplyCount`. While a topic is open, new messages linked to the same movement go into it; after resolving, a new link opens a new topic. `Resolve`/`Reopen` refuse repeating the current state. |
| `ChatMessage` | `TopicId` null = "Geral". `Kind` User/System. The message that opened a topic stays in the "Geral" with `OpenedTopicId`; the topic shows it first. User messages: edited by the author for 15 min (`EditedAt`), deleted at any time (`DeletedAt`, text cleared: "Mensagem apagada"). System messages never change (except the 5-minute merge). Max 2000 characters. |
| `ChatReadState` | Per user, account and topic (`Guid.Empty` = "Geral"): `LastReadAt`/`LastReadMessageId`. Unread = messages of others after the mark. |

Writes go through the account's actor, so two concurrent messages about the same movement never open two topics.

## System messages

The chat reads the movement events of the Accounts topic and talks about a movement **edited, deleted or
reverted by someone other than its creator** (`MovementEventReader`), and only about these fields: `category`, `subCategory`,
`value`, `date`, `paymentMethod`, `lines`. The chat writes a system line in the "Geral"; changes of the same movement by
the same editor within 5 minutes fold into one line (each field keeps its first "from" and takes the last "to"; a field
back to where it started disappears). The payload (`action`, editor, movement name, changes) is stored; the screens
render the text in their language ("Ana alterou a categoria de 'Jantar': Alimentação → Lazer") with the **Perguntar**
button.

## REST (`v1/account/{accountId}`)

| Route | Behavior |
|---|---|
| `GET messages?before=&take=50` | "Geral", newest page, oldest first in the page, `hasMore`. |
| `POST messages` `{ text, movementId? }` | With a movement: reply in the open topic of that movement, or open one. |
| `PATCH/DELETE messages/{id}` | Author only; edit within 15 min; system lines refused. |
| `GET topics?status=open\|resolved\|all` | Open first, then by last message; preview "Ana: …", unread, reply count. |
| `GET topics/{id}` | Topic + messages (opening message first). |
| `POST topics/{id}/messages` | Reply; replying in a resolved topic reopens it. |
| `POST topics/{id}/resolve` / `reopen` | Writes "Marcado como resolvido por {nome}" / "Reaberto por {nome}". |
| `POST read` `{ topicId?, lastReadMessageId }`, `GET unread` | `{ general, topics, total }`. |
| `GET movement-picker?q=` | Accounts' picker (last 60 days, by name), passed through. |

No access answers **403** (`17001`); 30 messages per minute per user, then **429** (`17012`, in memory, per replica).

## Permissions

Role permissions `chat.view` / `chat.write` (`AccountOperations.ChatView/ChatWrite`), on for Owner, Editor and Viewer by
default; not a plan entitlement. Accounts answers them in `GET v1/account/{id}/chat-access`
(`{ isMember, canView, canWrite, members[] }`).

## Hub

`JoinAccount(accountId)` → `true` and joins `account:{id}` when the caller has `chat.view`; `LeaveAccount(accountId)`.
Events, all with the account id first: `messageCreated`, `messageUpdated`, `messageDeleted`, `topicUpdated`,
`unreadChanged` (clients re-read `GET unread`, counts are per user).

## Notifications (Communications, through the Outbox)

| Type | To | Channels |
|---|---|---|
| `chat.topic_opened` | Creator of the movement, when someone else opens a topic about it | app + e-mail |
| `chat.topic_reply` | Participants of the topic (authors + who opened it), except the author | app |
| `chat.mention` | Members named with `@Nome` | app |

Values: `author`, `movement`, `account`, `link` (`/chat?topic={id}`). **No message text** leaves the chat.

## Accounts endpoints used by the chat

`GET v1/account/{id}/chat-access`, `POST v1/account/{id}/financial-movement/summaries` `{ ids[] }` (deleted included,
list format, max 100), `GET v1/account/{id}/financial-movement/picker?q=&days=60`.
