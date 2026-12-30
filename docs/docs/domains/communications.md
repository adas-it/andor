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
- **Push device**: a browser or installed web app where a person turned notices on (Web Push subscription). It belongs to
  the last person who turned them on there and is forgotten when its push service answers 404/410.
- **Recipient**: projection of the Users module, with language and marketing consent.

A template is resolved in this order: the requested variant, then a selection rule that applies, then the default.
Subject and body carry literal tokens (such as `{{name}}` or `<name>`) replaced by the request's `Values`.

Types and templates are maintained in the Admin portal. The seeded keys used by other modules are
`signup_verification_code`, `welcome`, `account_invite` and `task-reminder`.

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
| `GET` | `/v1/push` | The public key to subscribe with; `null` when push is off. |
| `PUT` | `/v1/push/devices` | Turns push on for the caller's device (`endpoint`, `p256dh`, `auth`). |
| `POST` | `/v1/push/devices/remove` | Turns it off (also done on sign-out). |

## Push

Web Push (RFC 8030/8291/8292), without a third-party provider: the Function encrypts the content for each device and posts
it to the push service of the browser. Only the known push services are accepted as addresses. On an iPhone or iPad it
works only for the web app added to the Home Screen (iOS 16.4 or later). When no device receives a push, the notice goes
to the in-app inbox, unless the notification already has an in-app delivery. A value `<path>` is the page opened on click.

It is off until the key pair exists (`npx web-push generate-vapid-keys`): `WebPush:PublicKey` on the service (ConfigVault
secret `web-push-public-key`; restart the service after setting it), and `WebPush:PublicKey` and `WebPush:PrivateKey`
(secret) on the Function; `WebPush:Subject` is optional (`mailto:` or `https:`; default `App:PublicUrl`). Changing the pair
invalidates every device.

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
