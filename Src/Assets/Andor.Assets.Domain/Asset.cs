using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Domain;

public enum AssetType
{
    Investment = 1,
    RealEstate = 2,
    Vehicle = 3,
    Business = 4,
    Other = 5,
}

public enum AssetLiquidity
{
    Daily = 1,
    Days30 = 2,
    Locked = 3,
    Illiquid = 4,
}

public enum AssetAttachmentKind
{
    Contract = 1,
    Proposal = 2,
    Insurance = 3,
    Invoice = 4,
    Other = 5,
}

public static class AssetErrorCode
{
    public static readonly DomainErrorCode InvalidAsset = DomainErrorCode.New(6_001);
    public static readonly DomainErrorCode AssetNotFound = DomainErrorCode.New(6_002);
    public static readonly DomainErrorCode PlanLimitReached = DomainErrorCode.New(6_003);
    public static readonly DomainErrorCode Forbidden = DomainErrorCode.New(6_004);
    public static readonly DomainErrorCode AttachmentNotFound = DomainErrorCode.New(6_005);
    public static readonly DomainErrorCode InvalidAttachment = DomainErrorCode.New(6_006);
    public static readonly DomainErrorCode AiNotConfigured = DomainErrorCode.New(6_007);
    public static readonly DomainErrorCode AiUnavailable = DomainErrorCode.New(6_008);
}

public sealed class AssetAttachment
{
    public const long MaxSizeBytes = 10 * 1024 * 1024;

    public static readonly IReadOnlySet<string> AllowedContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "application/pdf", "image/jpeg", "image/png", "image/heic" };

    public Guid Id { get; private set; }
    public Guid AssetId { get; private set; }
    public Guid AccountId { get; private set; }
    public AssetAttachmentKind Kind { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string BlobName { get; private set; } = string.Empty;
    public Guid UploadedByUserId { get; private set; }
    public DateTime UploadedAt { get; private set; }

    private AssetAttachment()
    {
    }

    public static AssetAttachment Create(
        Guid id,
        Guid assetId,
        Guid accountId,
        AssetAttachmentKind kind,
        string fileName,
        string contentType,
        long sizeBytes,
        string blobName,
        Guid uploadedByUserId,
        DateTime uploadedAt)
    {
        var safeName = Path.GetFileName(fileName);
        if (safeName.Length > 200)
        {
            safeName = safeName[..200];
        }

        return new AssetAttachment
        {
            Id = id,
            AssetId = assetId,
            AccountId = accountId,
            Kind = kind,
            FileName = safeName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            BlobName = blobName,
            UploadedByUserId = uploadedByUserId,
            UploadedAt = uploadedAt,
        };
    }
}

public sealed class AssetValuation
{
    public Guid Id { get; private set; }
    public Guid AssetId { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal Value { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private AssetValuation()
    {
    }

    internal AssetValuation(Guid id, Guid assetId, DateOnly date, decimal value, DateTime createdAt)
    {
        Id = id;
        AssetId = assetId;
        Date = date;
        Value = decimal.Round(value, 2);
        CreatedAt = createdAt;
    }
}

public sealed record AssetDetails(
    string Name,
    AssetType Type,
    string? Subtype,
    decimal CurrentValue,
    DateOnly ValueDate,
    decimal? MonthlyReturnRate,
    AssetLiquidity Liquidity,
    string? Institution,
    decimal? PurchaseValue,
    DateOnly? PurchaseDate,
    bool HasDebt,
    decimal? DebtBalance,
    decimal? DebtMonthlyPayment,
    DateOnly? DebtEndDate,
    string? Notes);

public sealed class Asset
{
    private readonly List<AssetValuation> _valuations = [];
    private readonly List<AssetAttachment> _attachments = [];

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public AssetType Type { get; private set; }
    public string? Subtype { get; private set; }
    public decimal CurrentValue { get; private set; }
    public DateOnly ValueDate { get; private set; }
    public decimal? MonthlyReturnRate { get; private set; }
    public AssetLiquidity Liquidity { get; private set; }
    public string? Institution { get; private set; }
    public decimal? PurchaseValue { get; private set; }
    public DateOnly? PurchaseDate { get; private set; }
    public bool HasDebt { get; private set; }
    public decimal? DebtBalance { get; private set; }
    public decimal? DebtMonthlyPayment { get; private set; }
    public DateOnly? DebtEndDate { get; private set; }
    public string? Notes { get; private set; }
    public bool Archived { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public IReadOnlyCollection<AssetValuation> Valuations => _valuations;
    public IReadOnlyCollection<AssetAttachment> Attachments => _attachments;

    private Asset()
    {
    }

    public decimal ComputeEstimatedValue(decimal contributionsSinceValueDate)
        => Type == AssetType.Investment
            ? decimal.Round(CurrentValue + contributionsSinceValueDate, 2)
            : CurrentValue;

    public decimal? ComputeEffectiveDebtBalance(decimal debtPaymentsSinceValueDate)
        => HasDebt
            ? decimal.Round(Math.Max(0m, (DebtBalance ?? 0m) - debtPaymentsSinceValueDate), 2)
            : null;

    public decimal ComputeNetValue(decimal contributionsSinceValueDate, decimal debtPaymentsSinceValueDate = 0m)
        => decimal.Round(ComputeEstimatedValue(contributionsSinceValueDate) - (ComputeEffectiveDebtBalance(debtPaymentsSinceValueDate) ?? 0m), 2);

    public static (DomainResult, Asset?) Create(Guid accountId, AssetDetails details, DateTime utcNow, int? activeLimit = null, int currentActiveCount = 0)
    {
        if (activeLimit is { } max && currentActiveCount >= max)
        {
            return (DomainResult.Failure(errors: [new Notification("limit", $"Plan limit of {max} active assets reached.", AssetErrorCode.PlanLimitReached)]), null);
        }

        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return (validation, null);
        }

        var id = Guid.NewGuid();
        var asset = new Asset
        {
            Id = id,
            AccountId = accountId,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
            Archived = false,
        };
        asset.Apply(details);
        asset._valuations.Add(new AssetValuation(Guid.NewGuid(), id, asset.ValueDate, asset.CurrentValue, utcNow));
        return (DomainResult.Success(), asset);
    }

    public DomainResult Update(AssetDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return validation;
        }

        var amountChanged = decimal.Round(details.CurrentValue, 2) != CurrentValue;
        var dateChanged = details.ValueDate != ValueDate;
        var effectiveDetails = amountChanged && !dateChanged
            ? details with { ValueDate = DateOnly.FromDateTime(utcNow) }
            : details;
        Apply(effectiveDetails);
        UpdatedAt = utcNow;
        if (amountChanged || dateChanged)
        {
            _valuations.Add(new AssetValuation(Guid.NewGuid(), Id, ValueDate, CurrentValue, utcNow));
        }

        return DomainResult.Success();
    }

    public (DomainResult, AssetValuation?) RecordValuation(DateOnly date, decimal value, DateTime utcNow)
    {
        if (value < 0)
        {
            return (DomainResult.Failure(errors: [new Notification("value", "Valuation cannot be negative.", AssetErrorCode.InvalidAsset)]), null);
        }

        var rounded = decimal.Round(value, 2);
        var valuation = new AssetValuation(Guid.NewGuid(), Id, date, rounded, utcNow);
        _valuations.Add(valuation);
        if (date >= ValueDate)
        {
            CurrentValue = rounded;
            ValueDate = date;
        }

        UpdatedAt = utcNow;
        return (DomainResult.Success(), valuation);
    }

    public void Archive(DateTime utcNow)
    {
        Archived = true;
        UpdatedAt = utcNow;
    }

    public DomainResult Unarchive(DateTime utcNow, int? activeLimit = null, int currentActiveCount = 0)
    {
        if (!Archived)
        {
            return DomainResult.Success();
        }

        if (activeLimit is { } max && currentActiveCount >= max)
        {
            return DomainResult.Failure(errors: [new Notification("limit", $"Plan limit of {max} active assets reached.", AssetErrorCode.PlanLimitReached)]);
        }

        Archived = false;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    private void Apply(AssetDetails details)
    {
        Name = details.Name.Trim();
        Type = details.Type;
        Subtype = string.IsNullOrWhiteSpace(details.Subtype) ? null : details.Subtype.Trim();
        CurrentValue = decimal.Round(details.CurrentValue, 2);
        ValueDate = details.ValueDate;
        MonthlyReturnRate = details.MonthlyReturnRate is { } r ? decimal.Round(r, 4) : null;
        Liquidity = details.Liquidity;
        Institution = string.IsNullOrWhiteSpace(details.Institution) ? null : details.Institution.Trim();
        PurchaseValue = details.PurchaseValue is { } pv ? decimal.Round(pv, 2) : null;
        PurchaseDate = details.PurchaseDate;
        HasDebt = details.HasDebt;
        DebtBalance = details.HasDebt && details.DebtBalance is { } db ? decimal.Round(db, 2) : null;
        DebtMonthlyPayment = details.HasDebt && details.DebtMonthlyPayment is { } dmp ? decimal.Round(dmp, 2) : null;
        DebtEndDate = details.HasDebt ? details.DebtEndDate : null;
        Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes.Trim();
    }

    private static DomainResult Validate(AssetDetails details)
    {
        var errors = new List<Notification>();
        if (string.IsNullOrWhiteSpace(details.Name) || details.Name.Trim().Length > 120)
        {
            errors.Add(new Notification("name", "Name is required and must be at most 120 characters.", AssetErrorCode.InvalidAsset));
        }

        if (!Enum.IsDefined(details.Type))
        {
            errors.Add(new Notification("type", "Invalid asset type.", AssetErrorCode.InvalidAsset));
        }

        if (!Enum.IsDefined(details.Liquidity))
        {
            errors.Add(new Notification("liquidity", "Invalid liquidity.", AssetErrorCode.InvalidAsset));
        }

        if (details.CurrentValue < 0)
        {
            errors.Add(new Notification("currentValue", "Current value cannot be negative.", AssetErrorCode.InvalidAsset));
        }

        if (details.PurchaseValue is < 0)
        {
            errors.Add(new Notification("purchaseValue", "Purchase value cannot be negative.", AssetErrorCode.InvalidAsset));
        }

        if (details.HasDebt)
        {
            if (details.DebtBalance is null or < 0)
            {
                errors.Add(new Notification("debtBalance", "Debt balance must be zero or positive when hasDebt is true.", AssetErrorCode.InvalidAsset));
            }

            if (details.DebtMonthlyPayment is < 0)
            {
                errors.Add(new Notification("debtMonthlyPayment", "Debt monthly payment cannot be negative.", AssetErrorCode.InvalidAsset));
            }
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }
}
