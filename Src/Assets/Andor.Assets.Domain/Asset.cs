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
    Person = 6,
    Pet = 7,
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
    public static readonly DomainErrorCode NoteNotFound = DomainErrorCode.New(6_009);
    public static readonly DomainErrorCode InvalidCover = DomainErrorCode.New(6_010);
    public static readonly DomainErrorCode ConcurrencyConflict = DomainErrorCode.New(6_011);
    public static readonly DomainErrorCode InvalidBroker = DomainErrorCode.New(6_012);
    public static readonly DomainErrorCode EntryNotFound = DomainErrorCode.New(6_013);
    public static readonly DomainErrorCode PartNotFound = DomainErrorCode.New(6_014);
    public static readonly DomainErrorCode InvalidTransfer = DomainErrorCode.New(6_015);
    public static readonly DomainErrorCode InvalidParts = DomainErrorCode.New(6_016);
    public static readonly DomainErrorCode AccountsUnavailable = DomainErrorCode.New(6_017);
    public static readonly DomainErrorCode MergeSameBroker = DomainErrorCode.New(6_018);
    public static readonly DomainErrorCode InvalidImport = DomainErrorCode.New(6_019);
    public static readonly DomainErrorCode ImportFileNotRecognized = DomainErrorCode.New(6_020);
    public static readonly DomainErrorCode ImportNothingNew = DomainErrorCode.New(6_022);
    public static readonly DomainErrorCode ImportFileInvalid = DomainErrorCode.New(6_023);
    public static readonly DomainErrorCode ImportAiQuota = DomainErrorCode.New(6_024);
    public static readonly DomainErrorCode ImportTooManyRows = DomainErrorCode.New(6_025);
    public static readonly DomainErrorCode InvalidTaxData = DomainErrorCode.New(6_026);
}

public static class AssetCoverRules
{
    public const long MaxSizeBytes = 2 * 1024 * 1024;

    public static readonly IReadOnlySet<string> AllowedContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "image/jpeg", "image/png", "image/webp" };
}

public sealed class AssetNote
{
    public const int MaxTextLength = 1000;

    public Guid Id { get; private set; }
    public Guid AssetId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid UserId { get; private set; }
    public DateOnly Date { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }

    private AssetNote()
    {
    }

    public static (DomainResult, AssetNote?) Create(
        Guid assetId,
        Guid accountId,
        Guid userId,
        DateOnly date,
        string text,
        DateTime utcNow)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxTextLength)
        {
            return (DomainResult.Failure(errors: [new Notification("text", $"Note text must be between 1 and {MaxTextLength} characters.", AssetErrorCode.InvalidAsset)]), null);
        }

        return (DomainResult.Success(), new AssetNote
        {
            Id = Guid.NewGuid(),
            AssetId = assetId,
            AccountId = accountId,
            UserId = userId,
            Date = date,
            Text = trimmed,
            CreatedAt = utcNow,
        });
    }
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
    string? Notes,
    string? TemplateKey = null,
    string? Color = null,
    byte? CoverScene = null,
    byte? Priority = null,
    bool? IsFavorite = null,
    Guid? ResponsibleUserId = null,
    string? Currency = null,
    string? DetailsJson = null);

public sealed class Asset
{
    private readonly List<AssetValuation> _valuations = [];
    private readonly List<AssetAttachment> _attachments = [];
    private readonly List<AssetNote> _notes = [];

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
    public string? TemplateKey { get; private set; }
    public string? Color { get; private set; }
    public byte CoverScene { get; private set; }
    public string? CoverBlobName { get; private set; }
    public byte Priority { get; private set; } = 3;
    public bool IsFavorite { get; private set; }
    public Guid? ResponsibleUserId { get; private set; }
    public string? Currency { get; private set; }

    /// <summary>Of a broker: the country where it is, asked by the tax summary.</summary>
    public string? BrokerCountry { get; private set; }
    public string? DetailsJson { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public bool Archived { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public IReadOnlyCollection<AssetValuation> Valuations => _valuations;
    public IReadOnlyCollection<AssetAttachment> Attachments => _attachments;
    public IReadOnlyCollection<AssetNote> AssetNotes => _notes;

    public bool IsNonFinancial => Type is AssetType.Person or AssetType.Pet;

    private Asset()
    {
    }

    public DomainResult SetBrokerCountry(string? country, DateTime utcNow)
    {
        if (Type != AssetType.Investment || TaxCountries.Normalize(country) is not { } code)
        {
            return DomainResult.Failure(errors: [new Notification("country", "Unknown country.", AssetErrorCode.InvalidTaxData)]);
        }

        BrokerCountry = code;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public decimal ComputeEstimatedValue(decimal contributionsSinceValueDate)
        => IsNonFinancial
            ? 0m
            : Type == AssetType.Investment
                ? decimal.Round(CurrentValue + contributionsSinceValueDate, 2)
                : CurrentValue;

    public decimal? ComputeEffectiveDebtBalance(decimal debtPaymentsSinceValueDate)
        => !IsNonFinancial && HasDebt
            ? decimal.Round(Math.Max(0m, (DebtBalance ?? 0m) - debtPaymentsSinceValueDate), 2)
            : null;

    public decimal ComputeNetValue(decimal contributionsSinceValueDate, decimal debtPaymentsSinceValueDate = 0m)
        => IsNonFinancial
            ? 0m
            : decimal.Round(ComputeEstimatedValue(contributionsSinceValueDate) - (ComputeEffectiveDebtBalance(debtPaymentsSinceValueDate) ?? 0m), 2);

    public static string DefaultTemplateKey(AssetType type) => type switch
    {
        AssetType.RealEstate => "house",
        AssetType.Vehicle => "car",
        AssetType.Person => "child",
        AssetType.Pet => "dog",
        _ => "blank",
    };

    public static string DefaultColor(AssetType type) => type switch
    {
        AssetType.Investment => "#2e7d32",
        AssetType.RealEstate => "#1e88e5",
        AssetType.Vehicle => "#5e35b1",
        AssetType.Business => "#ed6c02",
        AssetType.Person => "#d81b60",
        AssetType.Pet => "#00897b",
        _ => "#546e7a",
    };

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
            Priority = 3,
        };
        asset.Apply(details, isCreate: true);
        if (!asset.IsNonFinancial)
        {
            asset._valuations.Add(new AssetValuation(Guid.NewGuid(), id, asset.ValueDate, asset.CurrentValue, utcNow));
        }

        return (DomainResult.Success(), asset);
    }

    public DomainResult Update(AssetDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return validation;
        }

        var isNonFinancial = details.Type is AssetType.Person or AssetType.Pet;
        var amountChanged = !isNonFinancial && decimal.Round(details.CurrentValue, 2) != CurrentValue;
        var dateChanged = !isNonFinancial && details.ValueDate != ValueDate;
        var effectiveDetails = amountChanged && !dateChanged
            ? details with { ValueDate = DateOnly.FromDateTime(utcNow) }
            : details;
        Apply(effectiveDetails, isCreate: false);
        UpdatedAt = utcNow;
        if (!IsNonFinancial && (amountChanged || dateChanged))
        {
            _valuations.Add(new AssetValuation(Guid.NewGuid(), Id, ValueDate, CurrentValue, utcNow));
        }

        return DomainResult.Success();
    }

    public DomainResult UpdateAppearance(
        string? color,
        byte? coverScene,
        byte? priority,
        bool? isFavorite,
        Guid? responsibleUserId,
        bool clearResponsible,
        DateTime utcNow)
    {
        var errors = new List<Notification>();
        if (color is not null && !IsValidHexColor(color))
        {
            errors.Add(new Notification("color", "Color must be a #rrggbb hex string.", AssetErrorCode.InvalidAsset));
        }

        if (coverScene is > 3)
        {
            errors.Add(new Notification("coverScene", "Cover scene must be between 0 and 3.", AssetErrorCode.InvalidAsset));
        }

        if (priority is < 1 or > 5)
        {
            errors.Add(new Notification("priority", "Priority must be between 1 and 5.", AssetErrorCode.InvalidAsset));
        }

        if (errors.Count > 0)
        {
            return DomainResult.Failure(errors: errors);
        }

        if (color is not null) Color = color.Trim();
        if (coverScene.HasValue) CoverScene = coverScene.Value;
        if (priority.HasValue) Priority = priority.Value;
        if (isFavorite.HasValue) IsFavorite = isFavorite.Value;
        if (clearResponsible) ResponsibleUserId = null;
        else if (responsibleUserId.HasValue) ResponsibleUserId = responsibleUserId.Value;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void SetCover(string? blobName, DateTime utcNow)
    {
        CoverBlobName = string.IsNullOrWhiteSpace(blobName) ? null : blobName.Trim();
        UpdatedAt = utcNow;
    }

    public (DomainResult, AssetValuation?) RecordValuation(DateOnly date, decimal value, DateTime utcNow)
    {
        if (IsNonFinancial)
        {
            return (DomainResult.Failure(errors: [new Notification("type", "Person and pet assets do not record valuations.", AssetErrorCode.InvalidAsset)]), null);
        }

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

    public void SyncBrokerBalance(decimal balance, DateOnly date, DateTime utcNow)
    {
        CurrentValue = Math.Max(0m, decimal.Round(balance, 2));
        if (date > ValueDate)
        {
            ValueDate = date;
        }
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

    private void Apply(AssetDetails details, bool isCreate)
    {
        Name = details.Name.Trim();
        Type = details.Type;
        Subtype = string.IsNullOrWhiteSpace(details.Subtype) ? null : details.Subtype.Trim();
        var nonFinancial = Type is AssetType.Person or AssetType.Pet;
        CurrentValue = nonFinancial ? 0m : decimal.Round(details.CurrentValue, 2);
        ValueDate = details.ValueDate;
        MonthlyReturnRate = nonFinancial ? null : (details.MonthlyReturnRate is { } r ? decimal.Round(r, 4) : null);
        Liquidity = nonFinancial ? AssetLiquidity.Illiquid : details.Liquidity;
        Institution = string.IsNullOrWhiteSpace(details.Institution) ? null : details.Institution.Trim();
        PurchaseValue = nonFinancial ? null : (details.PurchaseValue is { } pv ? decimal.Round(pv, 2) : null);
        PurchaseDate = nonFinancial ? null : details.PurchaseDate;
        HasDebt = !nonFinancial && details.HasDebt;
        DebtBalance = HasDebt && details.DebtBalance is { } db ? decimal.Round(db, 2) : null;
        DebtMonthlyPayment = HasDebt && details.DebtMonthlyPayment is { } dmp ? decimal.Round(dmp, 2) : null;
        DebtEndDate = HasDebt ? details.DebtEndDate : null;
        Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes.Trim();

        if (!string.IsNullOrWhiteSpace(details.TemplateKey))
        {
            TemplateKey = details.TemplateKey.Trim();
        }
        else if (isCreate && string.IsNullOrWhiteSpace(TemplateKey))
        {
            TemplateKey = DefaultTemplateKey(Type);
        }

        if (!string.IsNullOrWhiteSpace(details.Color))
        {
            Color = details.Color.Trim();
        }
        else if (isCreate && string.IsNullOrWhiteSpace(Color))
        {
            Color = DefaultColor(Type);
        }

        if (details.CoverScene.HasValue)
        {
            CoverScene = details.CoverScene.Value;
        }

        if (details.Priority.HasValue)
        {
            Priority = details.Priority.Value;
        }
        else if (isCreate && Priority == 0)
        {
            Priority = 3;
        }

        if (details.IsFavorite.HasValue)
        {
            IsFavorite = details.IsFavorite.Value;
        }

        if (details.ResponsibleUserId.HasValue)
        {
            ResponsibleUserId = details.ResponsibleUserId.Value;
        }

        if (!string.IsNullOrWhiteSpace(details.Currency))
        {
            Currency = details.Currency.Trim().ToUpperInvariant();
        }

        if (details.DetailsJson is not null)
        {
            DetailsJson = string.IsNullOrWhiteSpace(details.DetailsJson) ? null : details.DetailsJson;
        }
    }

    private static bool IsValidHexColor(string color)
    {
        var trimmed = color.Trim();
        if (trimmed.Length != 7 || trimmed[0] != '#')
        {
            return false;
        }

        for (var i = 1; i < 7; i++)
        {
            var c = trimmed[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
            {
                return false;
            }
        }

        return true;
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

        if (details.HasDebt && details.Type is not (AssetType.Person or AssetType.Pet))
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

        if (details.TemplateKey is not null && details.TemplateKey.Trim().Length > 30)
        {
            errors.Add(new Notification("templateKey", "Template key must be at most 30 characters.", AssetErrorCode.InvalidAsset));
        }

        if (details.Color is not null && !IsValidHexColor(details.Color))
        {
            errors.Add(new Notification("color", "Color must be a #rrggbb hex string.", AssetErrorCode.InvalidAsset));
        }

        if (details.CoverScene is > 3)
        {
            errors.Add(new Notification("coverScene", "Cover scene must be between 0 and 3.", AssetErrorCode.InvalidAsset));
        }

        if (details.Priority is < 1 or > 5)
        {
            errors.Add(new Notification("priority", "Priority must be between 1 and 5.", AssetErrorCode.InvalidAsset));
        }

        if (details.Currency is not null && details.Currency.Trim().Length != 3)
        {
            errors.Add(new Notification("currency", "Currency must be a 3-letter ISO code.", AssetErrorCode.InvalidAsset));
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }
}
