# Subscriptions Domain

## Description

The Subscriptions domain (project family `Andor.Subscriptions.*`, folder `Src/Subscriptions`) owns **what a customer
has bought**: the commercial plans (Free, Pro, Plus, ...), their prices and entitlements, and the subscription of each
paying user. It answers "which features and limits apply to this paying user right now". It does **not** decide what a
member may do inside a budget (account roles, Budget domain) or who may use the Admin Portal (Identity groups).
Decisions: [ADR-0010](../architecture/adr/0010-plans-entitlements-and-account-permissions.md).

| Fact | Value |
|---|---|
| Deployable service | `subscriptions-api` (Aspire) |
| Public route prefix (reverse proxy) | `/subscriptions/*` |
| Actor system | `AndorSubscriptionsSystem` |
| DB schema | `Subscriptions` (outbox: `SubscriptionsOutbox`), context `SubscriptionsContext`, connection string `Subscriptions` |
| Integration topic | `andor-subscriptions-events` (`PlanCatalogChanged`, `SubscriptionChanged`) |

## Domain model

### `PlanCatalog`: aggregate root (single instance)

All plans are edited on one screen and saved together, so the catalog is one aggregate with one `Version`
(optimistic concurrency, also a database concurrency token). `Update(expectedVersion, updates, ...)` validates
everything first and applies nothing when one value is wrong; a save without real changes keeps the version.
Each saved change set appends a `PlanChangeLogEntry` (version, time, actor, one line per change).

| Entity | Notes |
|---|---|
| `Plan` | Stable `Code` (`free`, `pro`, `plus`), `Name`, `IsActive`, `IsDefault`, `SortOrder`, `Currency`. |
| `PlanPrice` | Versioned monthly price in minor units. A change closes the current price (`ValidTo`) and opens a new one, because provider prices are immutable and existing subscribers keep theirs. `ProviderPriceId` links the Stripe price. |
| `PlanEntitlement` | `(PlanId, Key)`: a feature (`Enabled`) or a limit (`LimitValue`, `IsUnlimited`). The value is kept when "Unlimited" is on, so switching it off restores it. A database check constraint enforces the shape. |

Rules:

- The default plan (Free) is always active and costs 0. It is what every user without a running subscription gets,
  and it never exists at the billing provider.
- Deactivating a plan only stops **new** subscriptions; running subscriptions keep it.
- Every key of the entitlement catalog (`EntitlementCatalog`, shared) must be configured on every plan. Unknown keys,
  wrong kinds and negative limits are rejected.
- Lowering a limit never deletes data: being over a limit only blocks new resources (checked where they are created).

### `Subscription`: aggregate root (one per paying user)

`UserId` (billing owner, unique), `PlanCode`, `Status` (`Active`, `Trialing`, `PastDue`, `Canceled`, `Expired`,
`Incomplete`), `Provider` (`Manual`, `Stripe`, `Apple`, `Google`), period end, `TrialEndsAt` (kept after the trial converts, so a second
trial is refused), provider ids. `NotifyTrialWillEnd` raises the `SubscriptionTrialWillEnd` integration event (Outbox). It is **running** while the status is
Active, Trialing or PastDue and the period end plus a 3-day renewal grace has not passed. Manual grants (administrators)
only accept active, non-default plans.

### `EffectivePlan`

`Resolve(userId, subscription, catalog, now)`: the running subscription's plan (even if deactivated since), otherwise
the default plan; plus the effective value of every entitlement. A missing value fails closed (off / 0).

## API

| Endpoint | Policy | Purpose |
|---|---|---|
| `GET v1/plans` | `subscriptions.admin` | Plans screen: plans, prices, limits (`{ value, unlimited }`), features, running subscriptions per plan, entitlement definitions, `version`. |
| `PUT v1/plans` | `subscriptions.admin` | Save all plans with the loaded `version`; `X-Changed-By` names the administrator. |
| `GET v1/plans/changes` | `subscriptions.admin` | Change log, newest first. |
| `GET v1/plans/public` | anonymous | Public pricing page (Kenobi landing): active plans in display order with price, features and limits (`null` = unlimited). No Stripe ids, subscriber counts or version. `Cache-Control: public, max-age=300, stale-while-revalidate=600`; reads the cached catalog. |
| `GET/PUT/DELETE v1/subscriptions/users/{userId}` | `subscriptions.admin` | Read, grant manually or cancel a paying user's subscription. |
| `GET v1/entitlements/users/{userId}` | `subscriptions.read` | Service-to-service read of a billing owner's entitlements. |
| `GET v1/me/plan` | authenticated | The caller's own plan as a paying user. |
| `POST v1/me/billing/trial` `{ planCode }` | authenticated | **202.** Starts the 14-day trial at Stripe without a card (`trial_period_days: 14`, `trial_settings.end_behavior.missing_payment_method: cancel`, `save_default_payment_method: on_subscription`). Plan must be purchasable; refused (`15113`) when the user already had a trial, `15109` while a subscription runs. The local plan changes only with the webhook. |
| `POST v1/me/billing/checkout` `{ planCode }` | authenticated | Stripe Checkout URL. With a running Stripe subscription **without a card** (trial): `mode: setup` (`setup_intent_data.metadata = { subscription_id, plan_code }`); the card becomes the default payment method and a different plan replaces the trial plan without proration. Without a subscription: `mode: subscription`, no trial. A subscription that already has a card: `15109`. |
| `GET v1/me/subscription` | authenticated | Billing screens: `{ planCode, status (trialing/active/past_due/...), trialEnd, currentPeriodEnd, cancelAtPeriodEnd, pauseResumesAt, paymentMethod { brand, last4 }, nextInvoice { amount, currency, date }, scheduledPlanCode, retentionOffers, provider }` (`provider`: `stripe`, `apple`, `google`, `manual`). Stripe data cached 45 s. **204** without a subscription. |
| `POST v1/me/billing/change-plan/preview` `{ planCode }` | authenticated | `{ kind: upgrade/downgrade/cancel, amountDueToday, currency, nextRenewalAmount, nextRenewalDate, effectiveAt }` (Stripe `invoices.create_preview` for an upgrade). |
| `POST v1/me/billing/change-plan` `{ planCode }` | authenticated | Upgrade: now, `proration_behavior: always_invoice`. Downgrade: Subscription Schedule at the period end. Default plan: `cancel_at_period_end`. During the trial any change applies now without proration. Choosing the current plan undoes a pending downgrade or cancellation (`15115` otherwise). |
| `POST v1/me/billing/cancel` `{ reason, comment? }` | authenticated | `cancel_at_period_end` + `cancellation_details` (`too_expensive`, `low_usage` as `unused`, `missing_features`, `other`; anything else `15116`). |
| `POST v1/me/billing/retention` `{ offer }` | authenticated | `discount`: applies `Stripe:RetentionCouponId` (offer hidden without it). `pause`: `pause_collection { behavior: void, resumes_at: +3 months }`, paying subscriptions only. Unavailable offer: `15114`. Accepting an offer keeps the subscription (undoes a pending cancellation). |
| `POST v1/me/billing/resume` | authenticated | Undoes `cancel_at_period_end` and the pause. |
| `POST v1/me/billing/portal` | authenticated | Stripe billing portal URL (update card, invoices). |
| `GET v1/me/billing/store/{apple\|google}/products` | authenticated | Mobile app: `{ accountToken, blockedBy, products[{ planCode, planName, interval, productId }] }`. `accountToken` goes with the purchase and ties it to the user. `blockedBy` names the provider that already charges the user. `products` is empty until the store is configured and products are linked. |
| `POST v1/me/billing/store/{apple\|google}/purchases` `{ token }` | authenticated | Applies a new or restored purchase after reading it from the store; answers like `GET v1/me/subscription`. Repeating it is safe. |
| `POST v1/webhooks/{apple\|google}` | anonymous, see below | Store notifications. Same status codes as Stripe's. |
| `POST v1/webhooks/stripe` | anonymous, `Stripe-Signature` | Stripe webhooks. 200 when handled, duplicated or irrelevant; 400 for a bad signature; 500 when Stripe should retry (price not linked yet); 503 while billing is not configured. |

`subscriptions.admin` requires the scope **and** the Identity `Admin` group (`groups` claim; role claims accepted for
external principals). In entitlement responses an unlimited limit is `null`.

## Billing (Stripe)

- **Configuration:** ConfigVault secrets `stripe-api-key` (`Stripe:ApiKey`) and `stripe-webhook-secret`
  (`Stripe:WebhookSecret`); `App:PublicUrl` is the kenobi address, and the checkout and portal return pages are
  appended to it. Without the secrets the service runs and billing endpoints answer `15108`.
- **Stripe dashboard:** one monthly recurring price per paid plan (same amount and currency as the plan); the
  billing portal configured to allow switching between those prices and canceling; a webhook endpoint
  `https://<gateway>/subscriptions/v1/webhooks/stripe` with at least `checkout.session.completed`,
  `customer.subscription.created`, `customer.subscription.updated`, `customer.subscription.deleted`,
  `customer.subscription.trial_will_end`, `invoice.paid` and `invoice.payment_failed`.
- **Managed Payments:** `Stripe:ManagedPaymentsEnabled: false` sends `managed_payments[enabled]=false` on every Checkout
  session. Needed while the account has Managed Payments on by default: it rejects `mode: setup` (trial to paid) and
  requires product tax codes.
- **Webhooks:** every event re-reads the subscription from Stripe, so statuses follow it (`invoice.paid` active,
  `invoice.payment_failed` past_due, `customer.subscription.deleted` canceled and back to the default plan).
  `checkout.session.completed` with `mode: setup` sets the default payment method and, when the chosen plan differs,
  changes the price with `proration_behavior: none`. `customer.subscription.trial_will_end` publishes
  `SubscriptionTrialWillEnd` through the Outbox (Communications: "your trial ends in 3 days"). Idempotent by event id.
- **Linking:** paste the `price_...` id on the Plans screen. A new amount needs a new Stripe price (the old one keeps
  selling to its existing subscribers until they change).
- **Tables:** `BillingCustomer` (user ↔ Stripe customer, metadata `user_id` on Stripe objects too; `TrialStartedAt`) and
  `ProcessedProviderEvent` (event ids already handled).
- **Statuses:** `active`, `trialing`, `past_due` keep the plan; `canceled`, `incomplete`, `incomplete_expired`,
  `unpaid`, `paused` and unknown ones do not.
- **Error codes:** `15108` not configured, `15109` already paying, `15110` plan not purchasable, `15111` Stripe price
  does not match, `15112` no billing account yet, `15113` trial already used, `15114` retention offer unavailable,
  `15115` already the current plan, `15116` unknown cancellation reason, `15106` no running paid subscription.

## Billing (App Store and Google Play)

Plans bought inside the mobile app. A purchase or a notification only says **which** subscription to look at; plan,
status and dates are always read from the store (App Store Server API, `purchases.subscriptionsv2`).

- **Owner:** the app sends `accountToken` (the user id) with the purchase (`appAccountToken`, obfuscated account id). A
  purchase of another user is refused (`15118`) and stays pending at the store until its owner signs in.
- **One provider at a time:** the running paid subscription wins and a purchase elsewhere is refused (`15109`). A Stripe
  trial gives way: it is set to end at its period end and the store subscription takes its place.
- **Finishing:** the app finishes the transaction only after a 200; the service acknowledges Google purchases. Google
  refunds a purchase that is not acknowledged in 3 days.
- **Changes and cancellation** happen only at the store; the Stripe endpoints do not act on a store subscription.
- **Configuration:** ConfigVault secrets `apple-iap-private-key` (`Stores:Apple:PrivateKey`, the `.p8` text) and
  `google-play-service-account` (`Stores:Google:ServiceAccount`, the JSON key). Not secret, in settings:
  `Stores:Apple:{BundleId, IssuerId, KeyId}` and `Stores:Google:{PackageName, PushAudience, PushServiceAccountEmail}`.
  Without them the app gets no products, purchases answer `15108` and the webhooks `503`.
- **Linking:** each plan price holds the product ids, unique across plans. App Store: the product id
  (`lemven_pro_monthly`). Google Play: `subscription:basePlan` (`lemven_pro:monthly`).
- **Notifications:** Apple, version 2, to `https://<gateway>/subscriptions/v1/webhooks/apple`; its signature is not
  checked, so it only makes the service read again a subscription it already knows. Google, a Pub/Sub push subscription
  with authentication to `https://<gateway>/subscriptions/v1/webhooks/google`; the token's audience and service account
  must match the settings.
- **Error codes:** `15117` the store does not know the purchase or it has ended, `15118` it belongs to another user.

## Not done yet

- Store purchases were tested with fakes only, never against the real stores.

- Coupons other than the retention coupon, taxes and yearly prices (only monthly prices are sold).
- Payment inside the web app (Payment Element, Express Checkout, 3-D Secure): checkout stays on Stripe's hosted page.
- Moving the billing owner of a budget to another paying user.
