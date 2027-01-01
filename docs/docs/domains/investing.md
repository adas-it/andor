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
| `GET` | `/tax-summary?year=` | Sales and dividends of a year, arranged for Portugal's IRS (`TaxSummaryOutput`). Base route `v1/account/{accountId}`. |
| `GET` | `/tax-summary/file?year=&lang=` | The same summary as a workbook. |
| `PUT` | `/tax-summary/brokers/{brokerId}`, `/holdings/{holdingId}`, `/dividends/{activityId}` | Country of the broker, corrections of a security, and tax of a dividend. |
| `GET` | `/securities?ticker=` | Securities of the shared list with this ticker. |

## Summary for Portugal's IRS

A help to organize the data, not an official document. Rules that are easy to break:

- Sales are matched to the **oldest** purchases of the same broker (`SaleLots`, CIRS article 43). The rest of Lemven uses the
  average cost, so the two results differ on purpose.
- Only brokers in euros take part. There is no official exchange rate yet.
- `Security` is the only table shared by all accounts. It holds public data (ISIN, ticker, country and code), never a name typed
  by a person nor who holds it. A correction is saved in the holdings of the account, not in the list.
- Importing a file again **completes** a saved dividend that lacks the gross amount or the tax, and keeps what a person typed.
  The new columns are not part of the row's content key, so files imported before them still match.

## Domain error codes

Broker and holding error codes live in `AssetErrorCode` (`6012?6018`):
`InvalidBroker` (`6012`), `EntryNotFound` (`6013`), `PartNotFound` (`6014`),
`InvalidTransfer` (`6015`), `InvalidParts` (`6016`), `AccountsUnavailable` (`6017`),
`MergeSameBroker` (`6018`). Country, ISIN or tax data that is not valid is `InvalidTaxData` (`6026`).

## Integration

- **Brokers ? Budget (`accounts-api`)**: Deposits and withdrawals can synchronize with Budget
  movements so cash leaving a checking account into a brokerage is accurately reflected in both
  CashFlow and net worth.
- **Brokers ? Goals (`goals-service`)**: Investment assets exposed by `assets-service` can be
  linked as `FundingAssets` on financial goals to compute real-time progress.
