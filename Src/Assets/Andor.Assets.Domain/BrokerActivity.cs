using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Domain;

public enum BrokerActivityKind
{
    Dividend = 1,
    ReturnOfCapital = 2,
    Interest = 3,
    Fee = 4,
    Adjustment = 5,
    Deposit = 6,
    Withdrawal = 7,
}

/// <summary>
/// Cash row of a broker file. It is history only: it never changes the broker's balance nor the budget's movements.
/// </summary>
public sealed class BrokerActivity
{
    public Guid Id { get; private set; }
    public Guid BrokerId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid ImportId { get; private set; }
    public BrokerActivityKind Kind { get; private set; }
    public DateOnly Date { get; private set; }

    /// <summary>Signed, in the broker's currency: what left the broker account is negative.</summary>
    public decimal Amount { get; private set; }
    public string? Ticker { get; private set; }
    public string? Name { get; private set; }
    public string ImportKey { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }

    private BrokerActivity()
    {
    }

    public static (DomainResult, BrokerActivity?) Create(
        Guid brokerId,
        Guid accountId,
        Guid importId,
        BrokerActivityKind kind,
        DateOnly date,
        decimal amount,
        string? ticker,
        string? name,
        string importKey,
        DateTime utcNow)
    {
        if (!Enum.IsDefined(kind))
        {
            return (DomainResult.Failure(errors: [new Notification("kind", "Invalid activity kind.", AssetErrorCode.InvalidImport)]), null);
        }

        if (string.IsNullOrWhiteSpace(importKey) || importKey.Length > HoldingTrade.MaxImportKeyLength)
        {
            return (DomainResult.Failure(errors: [new Notification("importKey", "Invalid import key.", AssetErrorCode.InvalidImport)]), null);
        }

        return (DomainResult.Success(), new BrokerActivity
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            AccountId = accountId,
            ImportId = importId,
            Kind = kind,
            Date = date,
            Amount = decimal.Round(amount, 2),
            Ticker = Clip(ticker, Holding.MaxTickerLength),
            Name = Clip(name, Holding.MaxNameLength),
            ImportKey = importKey,
            CreatedAt = utcNow,
        });
    }

    public void MoveToBroker(Guid targetBrokerId) => BrokerId = targetBrokerId;

    private static string? Clip(string? value, int max)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length > max ? trimmed[..max] : trimmed;
    }
}

/// <summary>One confirmed import. Its id comes from the client, so sending the same confirmation twice saves it once.</summary>
public sealed class BrokerImport
{
    public const int MaxFileNamesLength = 400;

    public Guid Id { get; private set; }
    public Guid BrokerId { get; private set; }
    public Guid AccountId { get; private set; }
    public string FileNames { get; private set; } = string.Empty;
    public int TradesCount { get; private set; }
    public int ActivitiesCount { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid CreatedByUserId { get; private set; }

    private BrokerImport()
    {
    }

    public static (DomainResult, BrokerImport?) Create(
        Guid id,
        Guid brokerId,
        Guid accountId,
        IEnumerable<string> fileNames,
        int tradesCount,
        int activitiesCount,
        Guid createdByUserId,
        DateTime utcNow)
    {
        if (id == Guid.Empty)
        {
            return (DomainResult.Failure(errors: [new Notification("importId", "Import id is required.", AssetErrorCode.InvalidImport)]), null);
        }

        var names = string.Join(", ", fileNames.Select(n => n.Trim()).Where(n => n.Length > 0));
        return (DomainResult.Success(), new BrokerImport
        {
            Id = id,
            BrokerId = brokerId,
            AccountId = accountId,
            FileNames = names.Length > MaxFileNamesLength ? names[..MaxFileNamesLength] : names,
            TradesCount = tradesCount,
            ActivitiesCount = activitiesCount,
            CreatedAt = utcNow,
            CreatedByUserId = createdByUserId,
        });
    }

    public void MoveToBroker(Guid targetBrokerId) => BrokerId = targetBrokerId;
}
