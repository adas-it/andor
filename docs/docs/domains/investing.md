# Investing & Brokers Domain

## Description

Investment tracking in Andor is implemented inside **`Andor.Assets.Service`** (`assets-service`,
folder `Src/Assets`) alongside [Personal Assets](personal-assets.md). Investments are represented
both as `AssetType.Investment` assets and through dedicated **Brokers** (`Broker`), **Broker
Parts** (sub-buckets / allocations), **Transfers** (contributions & withdrawals synchronized with
Budget movements), and **Holdings** (`Holding`).

| Fact | Value |
|---|---|
| Deployable service | `assets-service` (`Andor.Assets.Service`) |
| Public route prefix (reverse proxy) | `/assets/*` ? forwarded with `/assets` stripped |
| Controller base route | `v1/account/{accountId}/brokers` |
| Domain types | `Broker`, `Holding`, `Asset` (`AssetType.Investment`) in `Andor.Assets.Domain` |
| Synchronous HTTP dependency | `accounts-api` (membership/permissions and cash transfers linked to Budget movements) |

## Domain model

- **`Broker`** ? an investment institution or brokerage account belonging to a Budget account,
  tracking its current balance, cash transfer ledger (deposits / withdrawals), and optional
  sub-allocations (**parts**).
- **`Holding`** ? an individual investment position held inside a broker or investment asset.
- **Linked `Asset` (`AssetType.Investment`)** ? integrates brokerage balances into the account's
  consolidated net worth and allows [Goals](goals.md) to use investment assets as funding sources.

## Endpoints (`v1/account/{accountId}/brokers`)

All endpoints require Bearer JWT (`[Authorize]`) and verify account access with `accounts-api`.

| Method | Route | Description |
|---|---|---|
| `GET` | `/brokers` | Lists brokers with summary balances (`BrokerSummaryOutput`). |
| `GET` | `/brokers/{brokerId}` | Returns broker detail including transfers, parts, and holdings (`BrokerDetailOutput`). |
| `POST` | `/brokers/{brokerId}/balance` | Updates the broker's reported current balance (`UpdateBrokerBalanceInput`). |
| `POST` | `/brokers/{brokerId}/transfers` | Records a deposit or withdrawal transfer (`BrokerTransferInput`), optionally linking a Budget movement. |
| `PUT` / `DELETE` | `/brokers/{brokerId}/transfers/{entryId}` | Updates or removes a broker transfer entry. |
| `POST` / `PUT` / `DELETE` | `/brokers/{brokerId}/parts` (`/{partId}`) | Creates, updates, or deletes allocation sub-parts inside a broker. |
| `PUT` | `/brokers/{brokerId}/parts/values` | Bulk-updates current values across a broker's parts (`UpdateBrokerPartValuesInput`). |

## Domain error codes

Broker and holding error codes live in `AssetErrorCode` (`6012?6018`):
`InvalidBroker` (`6012`), `EntryNotFound` (`6013`), `PartNotFound` (`6014`),
`InvalidTransfer` (`6015`), `InvalidParts` (`6016`), `AccountsUnavailable` (`6017`),
`MergeSameBroker` (`6018`).

## Integration

- **Brokers ? Budget (`accounts-api`)**: Deposits and withdrawals can synchronize with Budget
  movements so cash leaving a checking account into a brokerage is accurately reflected in both
  CashFlow and net worth.
- **Brokers ? Goals (`goals-service`)**: Investment assets exposed by `assets-service` can be
  linked as `FundingAssets` on financial goals to compute real-time progress.
