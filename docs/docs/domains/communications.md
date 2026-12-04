# Communications Domain

## Description

The Communications domain is the single place where **outbound notifications** (e-mail, push and in-app) are
rendered and delivered. Any other bounded context (Onboarding, Accounts, Chat, ...) that needs to talk to a user does
**not** build the message itself: it asks for a **notification type** by key and passes only the dynamic values.

## Domain model

- **Notification type** (aggregate root): a stable `Key` (e.g. `welcome`), a name, a category
  (information or marketing), the enabled channels (`email`, `push`, `in_app`), templates and selection rules.
- **Template**: subject and body for one channel, variant and content language; one default per channel and language.
- **Selection rule**: picks a variant for a channel during a date window (seasonal templates).
- **Notification**: one request, with a delivery per channel, an idempotency key and retry state.
- **Recipient**: projection of the Users module, with language and marketing consent.

A template is resolved in this order: the requested variant, then a selection rule that applies, then the default.
Subject and body carry literal tokens (such as `{{name}}` or `<name>`) replaced by the request's `Values`.

Types and templates are maintained in the Admin portal. The seeded keys used by other modules are
`signup_verification_code`, `welcome` and `account_invite`.

## How Communications is invoked

```
module --Outbox--> "request-notification" queue
                          |
                          v
     Communications.Service: RequestNotificationConsumer
     (recipient enrichment, marketing consent, persists the Notification)
                          |
                          v
               "send-communication" queue
                          |
                          v
     Communications.External: SendCommunicationFunction (Azure Function, delivers)
```

The message on `request-notification` is a `RequestNotificationInput`:

```jsonc
{
  "Type": "signup_verification_code",
  "UserId": null,              // or RecipientEmail + ContentLanguage when no User exists yet
  "RecipientEmail": "ada@example.com",
  "ContentLanguage": "en",
  "Values": { "<code>": "123456", "<name>": "Ada" }
}
```

A recipient not yet synced from Users is abandoned, so Service Bus retries; any other failure is dead-lettered.
`send-communication` carries `{ "NotificationId": ... }` and is published only by the Communications outbox. The
Admin portal's test send takes the same path: it answers `pending` and the editor watches the list of tests.

## REST API

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/v1/notifications` | Request a notification; delivery is always through the queue. |
| `GET` | `/v1/notifications`, `/v1/notifications/{id}` | History. |
| `POST` | `/v1/notifications/{id}/retry` | Retry failed deliveries. |
| various | `/v1/notification-types/...` | Types, templates, selection rules, drafts, publishing and test send. |
| `GET` | `/v1/Communications/messages` | The caller's in-app inbox. |

## Configuration

`Andor.Communications.Service/appsettings.json`:

- `ServiceBus:QueueName`: the outbound queue (`send-communication`).
- `RequestNotificationQueue:QueueName`: the inbound queue (`request-notification`).
- `RecipientSyncSubscription`: subscription of the Users topic.
- `ConnectionStrings:Communication`: the `Communication` schema database.

SMTP is configured only on the Function (`Andor.Communications.External`): `ApplicationSettings:SmtpConfig`
in `local.settings.json` or the Function App settings; `EmailTest`, when set, redirects every outgoing e-mail.

## Domain error codes

See `Andor.Communications.Contracts/Responses/NotificationErrorCodes.cs`.
