using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Domain;

public enum HoldingTradeKind
{
    Buy = 1,
    Sell = 2,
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
    bool Oversold);

public sealed class Holding
{
    public const int MaxTickerLength = 20;
    public const int MaxNameLength = 120;

    public Guid Id { get; private set; }
    public Guid BrokerId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid? PartId { get; private set; }
    public string Ticker { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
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

    public static HoldingPosition ComputePosition(IEnumerable<HoldingTrade> trades, decimal currentPrice)
    {
        var ordered = trades
            .OrderBy(t => t.Date)
            .ThenBy(t => t.Kind == HoldingTradeKind.Buy ? 0 : 1)
            .ThenBy(t => t.CreatedAt)
            .ToList();

        decimal qty = 0m;
        decimal cost = 0m;
        decimal avg = 0m;
        bool oversold = false;

        foreach (var trade in ordered)
        {
            if (trade.Kind == HoldingTradeKind.Buy)
            {
                cost += trade.Quantity * trade.Price;
                qty += trade.Quantity;
                avg = qty > 0m ? cost / qty : 0m;
            }
            else
            {
                if (trade.Quantity > qty)
                {
                    qty = 0m;
                    cost = 0m;
                    avg = 0m;
                    oversold = true;
                }
                else
                {
                    cost -= trade.Quantity * avg;
                    qty -= trade.Quantity;
                    if (qty == 0m)
                    {
                        cost = 0m;
                        avg = 0m;
                    }
                }
            }
        }

        var roundedQty = decimal.Round(qty, 6);
        var roundedAvg = decimal.Round(avg, 6);
        var effectivePrice = currentPrice > 0m ? currentPrice : roundedAvg;
        var currentValue = decimal.Round(roundedQty * effectivePrice, 2);

        return new HoldingPosition(roundedQty, roundedAvg, effectivePrice, currentValue, oversold);
    }
}

public sealed class HoldingTrade
{
    public Guid Id { get; private set; }
    public Guid HoldingId { get; private set; }
    public Guid AccountId { get; private set; }
    public HoldingTradeKind Kind { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal Price { get; private set; }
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

        var roundedQty = decimal.Round(quantity, 6);
        if (roundedQty <= 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("quantity", "Quantity must be greater than zero.", AssetErrorCode.InvalidParts)]), null);
        }

        var roundedPrice = decimal.Round(price, 6);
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

    public DomainResult Update(HoldingTradeKind kind, DateOnly date, decimal quantity, decimal price)
    {
        if (!Enum.IsDefined(kind))
        {
            return DomainResult.Failure(errors: [new Notification("kind", "Invalid trade kind.", AssetErrorCode.InvalidParts)]);
        }

        var roundedQty = decimal.Round(quantity, 6);
        if (roundedQty <= 0m)
        {
            return DomainResult.Failure(errors: [new Notification("quantity", "Quantity must be greater than zero.", AssetErrorCode.InvalidParts)]);
        }

        var roundedPrice = decimal.Round(price, 6);
        if (roundedPrice < 0m)
        {
            return DomainResult.Failure(errors: [new Notification("price", "Price cannot be negative.", AssetErrorCode.InvalidParts)]);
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
