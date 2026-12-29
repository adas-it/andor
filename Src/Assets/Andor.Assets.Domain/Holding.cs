using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Domain;

public enum HoldingTradeKind
{
    Buy = 1,
    Sell = 2,

    /// <summary>Share split: <c>Quantity</c> is the number of shares held after it; the cost does not change.</summary>
    Split = 3,
}

public static class HoldingClasses
{
    public const string Stocks = "stocks";
    public const string SaferStocks = "safer-stocks";
    public const string RealEstateFunds = "real-estate-funds";
    public const string International = "international";
    public const string FixedIncome = "fixed-income";
    public const string Cash = "cash";
    public const string Crypto = "crypto";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Stocks,
        SaferStocks,
        RealEstateFunds,
        International,
        FixedIncome,
        Cash,
        Crypto,
    };

    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim().ToLowerInvariant();
        return Allowed.Contains(trimmed) ? trimmed : null;
    }
}

public sealed record HoldingPosition(
    decimal Quantity,
    decimal AveragePrice,
    decimal EffectivePrice,
    decimal CurrentValue,
    bool Oversold,
    decimal RealizedResult = 0m,
    IReadOnlyDictionary<Guid, decimal>? SaleResults = null);

public sealed class Holding
{
    public const int MaxTickerLength = 20;
    public const int MaxNameLength = 120;
    public const int MaxIsinLength = 12;

    public Guid Id { get; private set; }
    public Guid BrokerId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid? PartId { get; private set; }
    public string Ticker { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;

    /// <summary>International code of the security, known when the holding came from a broker file.</summary>
    public string? Isin { get; private set; }

    /// <summary>What the person corrected for the tax summary; null keeps the suggestion.</summary>
    public string? TaxCountry { get; private set; }
    public string? TaxCode { get; private set; }

    /// <summary>Traded on an exchange, or a share of an open fund.</summary>
    public bool? TaxListed { get; private set; }
    public string ClassKey { get; private set; } = HoldingClasses.Stocks;
    public decimal Price { get; private set; }
    public DateOnly? PriceDate { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private readonly List<HoldingTrade> _trades = [];
    public IReadOnlyCollection<HoldingTrade> Trades => _trades;

    private Holding()
    {
    }

    public static (DomainResult, Holding?) Create(
        Guid brokerId,
        Guid accountId,
        Guid? partId,
        string ticker,
        string name,
        string classKey,
        decimal price,
        DateOnly? priceDate,
        DateTime utcNow)
    {
        var trimmedTicker = ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedTicker) || trimmedTicker.Length > MaxTickerLength)
        {
            return (DomainResult.Failure(errors: [new Notification("ticker", $"Ticker must be between 1 and {MaxTickerLength} characters.", AssetErrorCode.InvalidParts)]), null);
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedName) || trimmedName.Length > MaxNameLength)
        {
            return (DomainResult.Failure(errors: [new Notification("name", $"Name must be between 1 and {MaxNameLength} characters.", AssetErrorCode.InvalidParts)]), null);
        }

        var normalizedClass = HoldingClasses.Normalize(classKey);
        if (normalizedClass is null)
        {
            return (DomainResult.Failure(errors: [new Notification("classKey", "Invalid holding class.", AssetErrorCode.InvalidParts)]), null);
        }

        var roundedPrice = decimal.Round(price, 6);
        if (roundedPrice < 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("price", "Price cannot be negative.", AssetErrorCode.InvalidParts)]), null);
        }

        return (DomainResult.Success(), new Holding
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            AccountId = accountId,
            PartId = partId == Guid.Empty ? null : partId,
            Ticker = trimmedTicker,
            Name = trimmedName,
            ClassKey = normalizedClass,
            Price = roundedPrice,
            PriceDate = priceDate,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
        });
    }

    public DomainResult Update(
        Guid? partId,
        string ticker,
        string name,
        string classKey,
        decimal price,
        DateOnly? priceDate,
        DateTime utcNow)
    {
        var trimmedTicker = ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedTicker) || trimmedTicker.Length > MaxTickerLength)
        {
            return DomainResult.Failure(errors: [new Notification("ticker", $"Ticker must be between 1 and {MaxTickerLength} characters.", AssetErrorCode.InvalidParts)]);
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedName) || trimmedName.Length > MaxNameLength)
        {
            return DomainResult.Failure(errors: [new Notification("name", $"Name must be between 1 and {MaxNameLength} characters.", AssetErrorCode.InvalidParts)]);
        }

        var normalizedClass = HoldingClasses.Normalize(classKey);
        if (normalizedClass is null)
        {
            return DomainResult.Failure(errors: [new Notification("classKey", "Invalid holding class.", AssetErrorCode.InvalidParts)]);
        }

        var roundedPrice = decimal.Round(price, 6);
        if (roundedPrice < 0m)
        {
            return DomainResult.Failure(errors: [new Notification("price", "Price cannot be negative.", AssetErrorCode.InvalidParts)]);
        }

        PartId = partId == Guid.Empty ? null : partId;
        Ticker = trimmedTicker;
        Name = trimmedName;
        ClassKey = normalizedClass;
        Price = roundedPrice;
        PriceDate = priceDate;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void SetIsin(string? isin, DateTime utcNow)
    {
        var trimmed = isin?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxIsinLength)
        {
            return;
        }

        Isin = trimmed;
        UpdatedAt = utcNow;
    }

    public DomainResult SetTax(string? country, string? code, bool? listed, DateTime utcNow)
    {
        var normalized = TaxCountries.Normalize(country);
        if ((!string.IsNullOrWhiteSpace(country) && normalized is null) || (code is not null && !TaxCodes.IsSale(code)))
        {
            return DomainResult.Failure(errors: [new Notification("tax", "Unknown country or code.", AssetErrorCode.InvalidTaxData)]);
        }

        TaxCountry = normalized;
        TaxCode = code;
        TaxListed = listed;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void DetachPart(DateTime utcNow)
    {
        PartId = null;
        UpdatedAt = utcNow;
    }

    public void MoveToBroker(Guid targetBrokerId, Guid? targetPartId, DateTime utcNow)
    {
        BrokerId = targetBrokerId;
        PartId = targetPartId == Guid.Empty ? null : targetPartId;
        UpdatedAt = utcNow;
    }

    public HoldingPosition ComputePosition()
        => ComputePosition(_trades, Price);

    /// <summary>Brokers round fractional shares, so a smaller leftover than this is not a position.</summary>
    public const decimal QuantityTolerance = 0.0000001m;

    public static HoldingPosition ComputePosition(IEnumerable<HoldingTrade> trades, decimal currentPrice)
    {
        decimal qty = 0m;
        decimal cost = 0m;
        decimal avg = 0m;
        decimal realized = 0m;
        var oversold = false;
        var saleResults = new Dictionary<Guid, decimal>();

        foreach (var trade in InOrder(trades))
        {
            switch (trade.Kind)
            {
                case HoldingTradeKind.Buy:
                    cost += trade.Quantity * trade.Price;
                    qty += trade.Quantity;
                    avg = qty > 0m ? cost / qty : 0m;
                    break;

                case HoldingTradeKind.Split:
                    // Only the number of shares changes; without shares there is nothing to split.
                    if (qty > 0m)
                    {
                        qty = trade.Quantity;
                        avg = cost / qty;
                    }

                    break;

                default:
                    var covered = Math.Min(trade.Quantity, qty);
                    var result = trade.ReportedResult ?? decimal.Round(covered * (trade.Price - avg), 2);
                    saleResults[trade.Id] = result;
                    realized += result;

                    if (trade.Quantity > qty + QuantityTolerance)
                    {
                        oversold = true;
                    }

                    cost -= covered * avg;
                    qty -= covered;
                    if (qty <= QuantityTolerance)
                    {
                        qty = 0m;
                        cost = 0m;
                        avg = 0m;
                    }

                    break;
            }
        }

        var roundedQty = decimal.Round(qty, HoldingTrade.QuantityDecimals);
        var roundedAvg = decimal.Round(avg, 6);
        var effectivePrice = currentPrice > 0m ? currentPrice : roundedAvg;
        var currentValue = decimal.Round(roundedQty * effectivePrice, 2);

        return new HoldingPosition(roundedQty, roundedAvg, effectivePrice, currentValue, oversold, realized, saleResults);
    }

    /// <summary>
    /// Trades of the same day follow their time when it is known (broker file). Typed trades have no time: buys count from the
    /// start of the day and sells at its end.
    /// </summary>
    public static IReadOnlyList<HoldingTrade> InOrder(IEnumerable<HoldingTrade> trades)
        => trades
            .OrderBy(t => t.Date)
            .ThenBy(t => t.ExecutedAt?.TimeOfDay ?? DefaultTime(t.Kind))
            .ThenBy(t => KindRank(t.Kind))
            .ThenBy(t => t.CreatedAt)
            .ToList();

    /// <summary>At the same instant: buys, then the split, then sells.</summary>
    private static int KindRank(HoldingTradeKind kind) => kind switch
    {
        HoldingTradeKind.Buy => 0,
        HoldingTradeKind.Split => 1,
        _ => 2,
    };

    private static TimeSpan DefaultTime(HoldingTradeKind kind) => kind switch
    {
        HoldingTradeKind.Buy => TimeSpan.Zero,
        HoldingTradeKind.Split => TimeSpan.FromHours(12),
        _ => TimeSpan.FromHours(24),
    };
}

public sealed class HoldingTrade
{
    public const int QuantityDecimals = 10;
    public const int PriceDecimals = 10;
    public const int MaxImportKeyLength = 80;

    public Guid Id { get; private set; }
    public Guid HoldingId { get; private set; }
    public Guid AccountId { get; private set; }
    public HoldingTradeKind Kind { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal Price { get; private set; }

    /// <summary>Taxes and conversion fees charged by the broker, kept out of <see cref="Price"/>.</summary>
    public decimal Fees { get; private set; }

    /// <summary>Result of the sale as the broker states it (before fees); it wins over the calculated one.</summary>
    public decimal? ReportedResult { get; private set; }

    public DateTime? ExecutedAt { get; private set; }

    /// <summary>Identity of the row in the broker file, so the same row is never imported twice.</summary>
    public string? ImportKey { get; private set; }
    public Guid? ImportId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private HoldingTrade()
    {
    }

    public static (DomainResult, HoldingTrade?) Create(
        Guid holdingId,
        Guid accountId,
        HoldingTradeKind kind,
        DateOnly date,
        decimal quantity,
        decimal price,
        DateTime utcNow)
    {
        if (!Enum.IsDefined(kind))
        {
            return (DomainResult.Failure(errors: [new Notification("kind", "Invalid trade kind.", AssetErrorCode.InvalidParts)]), null);
        }

        var roundedQty = decimal.Round(quantity, QuantityDecimals);
        if (roundedQty <= 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("quantity", "Quantity must be greater than zero.", AssetErrorCode.InvalidParts)]), null);
        }

        var roundedPrice = decimal.Round(price, PriceDecimals);
        if (roundedPrice < 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("price", "Price cannot be negative.", AssetErrorCode.InvalidParts)]), null);
        }

        return (DomainResult.Success(), new HoldingTrade
        {
            Id = Guid.NewGuid(),
            HoldingId = holdingId,
            AccountId = accountId,
            Kind = kind,
            Date = date,
            Quantity = roundedQty,
            Price = roundedPrice,
            CreatedAt = utcNow,
        });
    }

    /// <summary>Marks a trade that came from a broker file.</summary>
    public void SetImport(Guid importId, string importKey, DateTime? executedAt, decimal fees, decimal? reportedResult)
    {
        ImportId = importId;
        ImportKey = importKey;
        ExecutedAt = executedAt;
        Fees = decimal.Round(fees, 2);
        ReportedResult = Kind == HoldingTradeKind.Sell && reportedResult.HasValue ? decimal.Round(reportedResult.Value, 2) : null;
    }

    public DomainResult Update(HoldingTradeKind kind, DateOnly date, decimal quantity, decimal price)
    {
        if (!Enum.IsDefined(kind))
        {
            return DomainResult.Failure(errors: [new Notification("kind", "Invalid trade kind.", AssetErrorCode.InvalidParts)]);
        }

        var roundedQty = decimal.Round(quantity, QuantityDecimals);
        if (roundedQty <= 0m)
        {
            return DomainResult.Failure(errors: [new Notification("quantity", "Quantity must be greater than zero.", AssetErrorCode.InvalidParts)]);
        }

        var roundedPrice = decimal.Round(price, PriceDecimals);
        if (roundedPrice < 0m)
        {
            return DomainResult.Failure(errors: [new Notification("price", "Price cannot be negative.", AssetErrorCode.InvalidParts)]);
        }

        // A corrected trade is the person's data: what the broker stated for the old values no longer applies.
        if (kind != Kind || roundedQty != Quantity || roundedPrice != Price)
        {
            ReportedResult = null;
        }

        if (date != Date)
        {
            ExecutedAt = null;
        }

        Kind = kind;
        Date = date;
        Quantity = roundedQty;
        Price = roundedPrice;
        return DomainResult.Success();
    }
}

public sealed class ExchangeRate
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public decimal UnitsPerAccountUnit { get; private set; }
    public DateOnly Date { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private ExchangeRate()
    {
    }

    public static (DomainResult, ExchangeRate?) Create(
        Guid accountId,
        string currency,
        decimal unitsPerAccountUnit,
        DateOnly date,
        DateTime utcNow)
    {
        var normalized = currency?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalized.Length != 3 || !normalized.All(char.IsLetter))
        {
            return (DomainResult.Failure(errors: [new Notification("currency", "Currency must be a 3-letter ISO code.", AssetErrorCode.InvalidAsset)]), null);
        }

        var rounded = decimal.Round(unitsPerAccountUnit, 6);
        if (rounded <= 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("unitsPerAccountUnit", "Exchange rate must be greater than zero.", AssetErrorCode.InvalidAsset)]), null);
        }

        return (DomainResult.Success(), new ExchangeRate
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Currency = normalized,
            UnitsPerAccountUnit = rounded,
            Date = date,
            UpdatedAt = utcNow,
        });
    }

    public DomainResult Update(decimal unitsPerAccountUnit, DateOnly date, DateTime utcNow)
    {
        var rounded = decimal.Round(unitsPerAccountUnit, 6);
        if (rounded <= 0m)
        {
            return DomainResult.Failure(errors: [new Notification("unitsPerAccountUnit", "Exchange rate must be greater than zero.", AssetErrorCode.InvalidAsset)]);
        }

        UnitsPerAccountUnit = rounded;
        Date = date;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public decimal ConvertToAccountCurrency(decimal amountInForeignCurrency)
        => decimal.Round(amountInForeignCurrency / UnitsPerAccountUnit, 2);
}
