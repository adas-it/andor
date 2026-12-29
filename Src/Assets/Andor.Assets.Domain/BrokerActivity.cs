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
    public string? Isin { get; private set; }

    /// <summary>Of a dividend: before the tax withheld abroad. <see cref="Amount"/> is what entered the account.</summary>
    public decimal? GrossAmount { get; private set; }
    public decimal? ForeignTax { get; private set; }

    /// <summary>The tax as the file states it, when it is in a currency the file does not convert ("1.50 USD").</summary>
    public string? TaxNote { get; private set; }
    public decimal? PortugueseTax { get; private set; }

    /// <summary>NIF of who withheld the tax in Portugal.</summary>
    public string? PayerTaxId { get; private set; }
    public string? TaxCountry { get; private set; }
    public string? TaxCode { get; private set; }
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

    public const int MaxTaxNoteLength = 40;
    public const int PayerTaxIdLength = 9;

    /// <summary>What the broker file says about a dividend. It only fills what is empty: what the person typed stays.</summary>
    public bool FillTax(decimal? gross, decimal? foreignTax, string? note, string? isin)
    {
        if (!CanFill(gross, foreignTax, note))
        {
            return false;
        }

        ForeignTax ??= Round(foreignTax);
        GrossAmount ??= Round(gross) ?? (ForeignTax is { } tax ? Amount + tax + (PortugueseTax ?? 0m) : null);
        TaxNote ??= Clip(note, MaxTaxNoteLength);
        SetIsin(isin);
        return true;
    }

    public void SetIsin(string? isin)
        => Isin ??= isin?.Trim().ToUpperInvariant() is { Length: Holding.MaxIsinLength } code ? code : null;

    /// <summary>Whether the file has something about the tax that is not saved yet.</summary>
    public bool CanFill(decimal? gross, decimal? foreignTax, string? note)
        => Kind == BrokerActivityKind.Dividend &&
           ((gross is not null && GrossAmount is null) || (foreignTax is not null && ForeignTax is null) ||
            (!string.IsNullOrWhiteSpace(note) && TaxNote is null && ForeignTax is null));

    /// <summary>What the person typed in the tax summary.</summary>
    public DomainResult SetTax(decimal? gross, decimal? foreignTax, decimal? portugueseTax, string? payerTaxId, string? country, string? code)
    {
        var normalized = TaxCountries.Normalize(country);
        var payer = string.IsNullOrWhiteSpace(payerTaxId) ? null : payerTaxId.Trim();
        if (Kind != BrokerActivityKind.Dividend ||
            foreignTax is < 0m or > MaxAmount || portugueseTax is < 0m or > MaxAmount || Math.Abs(gross ?? 0m) > MaxAmount ||
            (payer is not null && (payer.Length != PayerTaxIdLength || !payer.All(char.IsAsciiDigit))) ||
            (!string.IsNullOrWhiteSpace(country) && normalized is null) || (code is not null && !TaxCodes.IsDividend(code)))
        {
            return DomainResult.Failure(errors: [new Notification("tax", "Invalid tax data.", AssetErrorCode.InvalidTaxData)]);
        }

        GrossAmount = Round(gross);
        ForeignTax = Round(foreignTax);
        PortugueseTax = Round(portugueseTax);
        PayerTaxId = payer;
        TaxCountry = normalized;
        TaxCode = code;
        return DomainResult.Success();
    }

    private const decimal MaxAmount = 1_000_000_000_000m;

    private static decimal? Round(decimal? value) => value is { } v ? decimal.Round(v, 2) : null;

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
