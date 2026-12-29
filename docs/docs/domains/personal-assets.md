# Personal Assets & Wealth Domain

## Description

The **Assets** bounded context (`Andor.Assets.*`, folder `Src/Assets`, service `assets-service`)
tracks an account's **physical possessions, investments, liabilities/valuations, people/pets, and
businesses** in one unified wealth ledger. It combines personal assets (real estate, vehicles,
equipment, dependents) with investment portfolios and brokers (see [Investing](investing.md) for
the broker/holdings surface).

| Fact | Value |
|---|---|
| Deployable service | `assets-service` (`Andor.Assets.Service`) |
| Public route prefix (reverse proxy) | `/assets/*` → forwarded with `/assets` stripped |
| Controller base routes | `v1/account/{accountId}/assets`, `v1/account/{accountId}/brokers` |
| DB schema | `Assets` (`AssetsDbContext`) |
| Synchronous HTTP dependency | `accounts-api` (membership/permissions, linked movements & running costs) |
| Synchronous consumers | `goals-service` reads funding asset balances from `assets-service` |
| Integration topic consumed | `andor-accounts-events` (`AccountsEventsConsumer`) |

## Domain model

### `Asset` — aggregate root

| Field | Notes |
|---|---|
| `Id`, `AccountId` | Scoped to a Budget account. |
| `Name`, `Type` (`AssetType`) | `Investment = 1`, `RealEstate = 2`, `Vehicle = 3`, `Business = 4`, `Other = 5`, `Person = 6`, `Pet = 7`. |
| `Liquidity` (`AssetLiquidity`) | `Daily = 1`, `Days30 = 2`, `Locked = 3`, `Illiquid = 4`. |
| Valuations & Debt | Current estimated value, valuation history (`POST /valuations`), and associated liability/financing balance for net-worth calculation. |
| `Appearance` & `Cover` | Color, cover scene, favorite flag, responsible user, and optional custom cover photo (`AssetCoverRules`: ≤ 2 MiB, JPEG/PNG/WebP). |
| `Archived` | Archive/unarchive lifecycle without losing valuation or movement history. |
| `Notes` (`AssetNote[]`) | Dated member notes (up to 1,000 characters). |
| `Attachments` (`AssetAttachment[]`) | Binary documents (`Contract`, `Proposal`, `Insurance`, `Invoice`, `Other`; ≤ 10 MiB; PDF/JPEG/PNG/HEIC) stored in Blob storage, with optional AI extraction for contract/policy details. |

## Endpoints (`v1/account/{accountId}/assets`)

All endpoints require Bearer JWT (`[Authorize]`) and validate account permissions with `accounts-api`.

| Method | Route | Description |
|---|---|---|
| `GET` | `/assets` | Lists assets and wealth summary (`AssetsListOutput`). Query: `includeArchived`, `year`. |
| `GET` | `/assets/{assetId}` | Retrieves an asset with valuations, notes, attachments, and annual movement totals (`AssetOutput`). |
| `POST` | `/assets` | Creates a new asset (`AssetInput`). |
| `PUT` | `/assets/{assetId}` | Updates asset metadata (`AssetInput`). |
| `POST` | `/assets/{assetId}/valuations` | Records a new valuation snapshot (`AssetValuationInput`). |
| `POST` | `/assets/{assetId}/archive` · `/unarchive` | Archives or restores an asset. |
| `DELETE` | `/assets/{assetId}` | Deletes the asset. |
| `PATCH` | `/assets/{assetId}/appearance` | Updates color, scene, favorite, or responsible user. |
| `PUT` / `GET` / `DELETE` | `/assets/{assetId}/cover` | Uploads (`multipart/form-data`, ≤ 2 MiB), streams (binary), or deletes the custom cover photo. |
| `POST` / `DELETE` | `/assets/{assetId}/notes` (`/{noteId}`) | Adds or deletes a dated note on the asset. |
| `POST` / `GET` / `DELETE` | `/assets/{assetId}/attachments` | Uploads (`multipart/form-data`, ≤ 10 MiB), downloads, deletes, or runs AI extraction on supporting documents. |
| `POST` | `/assets/batch` | Batch lookup of asset metadata/balances (used by [Goals](goals.md) and UI cross-references). |
| `GET` | `/assets/usage` | Returns asset count for subscription entitlement checks. |

## Domain error codes (`AssetErrorCode`)

| Code | Name | Meaning |
|---|---|---|
| `6001` | `InvalidAsset` | Validation error on asset fields or note text. |
| `6002` | `AssetNotFound` | Asset not found (`404`). |
| `6003` | `PlanLimitReached` | Account's subscription entitlement limit for assets was reached. |
| `6004` | `Forbidden` | Caller lacks permission on the account (`403`). |
| `6005`–`6006` | `AttachmentNotFound`, `InvalidAttachment` | Attachment missing, too large, or unsupported MIME type. |
| `6007`–`6008` | `AiNotConfigured`, `AiUnavailable` | AI document extraction not configured or temporarily unavailable. |
| `6009` | `NoteNotFound` | Asset note not found (`404`). |
| `6010` | `InvalidCover` | Cover photo invalid, too large, or unsupported MIME type. |
| `6011` | `ConcurrencyConflict` | Optimistic concurrency mismatch (`409`). |
| `6012`–`6018` | Broker / Holding errors | `InvalidBroker`, `EntryNotFound`, `PartNotFound`, `InvalidTransfer`, `InvalidParts`, `AccountsUnavailable`, `MergeSameBroker`. |

## Integration with other services

```mermaid
flowchart LR
    UI["Kenobi Web SPA"] -->|"HTTPS via YARP (/assets)"| AST["assets-service"]
    AST -->|"HTTP: membership, permissions,<br/>linked movements & running costs"| ACC["accounts-api"]
    GOL["goals-service"] -->|"HTTP: funding asset values<br/>& batch lookup"| AST
    SB[("Azure Service Bus<br/>andor-accounts-events")] -->|"AccountsEventsConsumer"| AST
```
