using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Domain;

public enum BrokerEntryKind
{
    Opening = 1,
    Deposit = 2,
    Withdrawal = 3,
    Gain = 4,
    Loss = 5,
    Merge = 6,
}

public enum BrokerPartKind
{
    Reserved = 1,
    Subject = 2,
    Free = 3,
}

public enum BrokerPartSubjectType
{
    Asset = 1,
    Project = 2,
}

public sealed class BrokerEntry
{
    public const int MaxNoteLength = 300;

    public Guid Id { get; private set; }
    public Guid BrokerId { get; private set; }
    public Guid AccountId { get; private set; }
    public BrokerEntryKind Kind { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal Amount { get; private set; }
    public string? Note { get; private set; }
    public Guid? MovementId { get; private set; }
    public Guid? PaymentMethodId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid CreatedByUserId { get; private set; }

    public decimal SignedAmount => Kind is BrokerEntryKind.Withdrawal or BrokerEntryKind.Loss
        ? -Math.Abs(Amount)
        : Amount;

    private BrokerEntry()
    {
    }

    public static (DomainResult, BrokerEntry?) Create(
        Guid brokerId,
        Guid accountId,
        BrokerEntryKind kind,
        DateOnly date,
        decimal amount,
        string? note,
        Guid? movementId,
        Guid? paymentMethodId,
        Guid createdByUserId,
        DateTime utcNow)
    {
        var rounded = decimal.Round(amount, 2);
        if (kind != BrokerEntryKind.Opening && kind != BrokerEntryKind.Merge && rounded <= 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("amount", "Amount must be greater than zero.", AssetErrorCode.InvalidTransfer)]), null);
        }

        if (kind == BrokerEntryKind.Opening && rounded < 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("amount", "Opening balance cannot be negative.", AssetErrorCode.InvalidTransfer)]), null);
        }

        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (trimmedNote?.Length > MaxNoteLength)
        {
            trimmedNote = trimmedNote[..MaxNoteLength];
        }

        return (DomainResult.Success(), new BrokerEntry
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            AccountId = accountId,
            Kind = kind,
            Date = date,
            Amount = rounded,
            Note = trimmedNote,
            MovementId = movementId,
            PaymentMethodId = paymentMethodId,
            CreatedAt = utcNow,
            CreatedByUserId = createdByUserId,
        });
    }

    public DomainResult UpdateTransfer(DateOnly date, decimal amount, Guid? paymentMethodId, string? note)
    {
        var rounded = decimal.Round(amount, 2);
        if (rounded <= 0m)
        {
            return DomainResult.Failure(errors: [new Notification("amount", "Amount must be greater than zero.", AssetErrorCode.InvalidTransfer)]);
        }

        Date = date;
        Amount = rounded;
        PaymentMethodId = paymentMethodId;
        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Note = trimmedNote?.Length > MaxNoteLength ? trimmedNote[..MaxNoteLength] : trimmedNote;
        return DomainResult.Success();
    }
}

public sealed class BrokerPart
{
    public const int MaxNameLength = 80;

    public Guid Id { get; private set; }
    public Guid BrokerId { get; private set; }
    public Guid AccountId { get; private set; }
    public BrokerPartKind Kind { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Color { get; private set; }
    public decimal Value { get; private set; }
    public BrokerPartSubjectType? SubjectType { get; private set; }
    public Guid? SubjectId { get; private set; }
    public int Order { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private readonly List<BrokerPartTarget> _targets = [];
    public IReadOnlyCollection<BrokerPartTarget> Targets => _targets;

    private BrokerPart()
    {
    }

    public static (DomainResult, BrokerPart?) Create(
        Guid brokerId,
        Guid accountId,
        BrokerPartKind kind,
        string name,
        string? color,
        decimal value,
        BrokerPartSubjectType? subjectType,
        Guid? subjectId,
        int order,
        DateTime utcNow)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            return (DomainResult.Failure(errors: [new Notification("name", $"Part name must be between 1 and {MaxNameLength} characters.", AssetErrorCode.InvalidParts)]), null);
        }

        var rounded = decimal.Round(value, 2);
        if (rounded < 0m)
        {
            return (DomainResult.Failure(errors: [new Notification("value", "Part value cannot be negative.", AssetErrorCode.InvalidParts)]), null);
        }

        if (kind == BrokerPartKind.Subject && (subjectType is null || subjectId is null || subjectId == Guid.Empty))
        {
            return (DomainResult.Failure(errors: [new Notification("subjectId", "Subject parts require a subject type and subject id.", AssetErrorCode.InvalidParts)]), null);
        }

        return (DomainResult.Success(), new BrokerPart
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            AccountId = accountId,
            Kind = kind,
            Name = trimmed,
            Color = NormalizeColor(color),
            Value = rounded,
            SubjectType = kind == BrokerPartKind.Subject ? subjectType : null,
            SubjectId = kind == BrokerPartKind.Subject ? subjectId : null,
            Order = order,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
        });
    }

    public DomainResult UpdateMetadata(
        string name,
        string? color,
        BrokerPartKind? kind,
        BrokerPartSubjectType? subjectType,
        Guid? subjectId,
        DateTime utcNow)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            return DomainResult.Failure(errors: [new Notification("name", $"Part name must be between 1 and {MaxNameLength} characters.", AssetErrorCode.InvalidParts)]);
        }

        var nextKind = kind ?? Kind;
        if (nextKind == BrokerPartKind.Subject && (subjectType is null || subjectId is null || subjectId == Guid.Empty))
        {
            return DomainResult.Failure(errors: [new Notification("subjectId", "Subject parts require a subject type and subject id.", AssetErrorCode.InvalidParts)]);
        }

        Name = trimmed;
        Color = NormalizeColor(color);
        Kind = nextKind;
        SubjectType = nextKind == BrokerPartKind.Subject ? subjectType : null;
        SubjectId = nextKind == BrokerPartKind.Subject ? subjectId : null;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void SetValue(decimal value, DateTime utcNow)
    {
        Value = Math.Max(0m, decimal.Round(value, 2));
        UpdatedAt = utcNow;
    }

    public void ReassignBroker(Guid targetBrokerId, int newOrder, DateTime utcNow)
    {
        BrokerId = targetBrokerId;
        Order = newOrder;
        UpdatedAt = utcNow;
    }

    private static string? NormalizeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        var c = color.Trim();
        return c.Length == 7 && c[0] == '#' ? c : null;
    }
}

public sealed class BrokerPartTarget
{
    public const int MaxLabelLength = 60;

    public Guid Id { get; private set; }
    public Guid PartId { get; private set; }
    public Guid BrokerId { get; private set; }
    public Guid AccountId { get; private set; }
    public string BucketKey { get; private set; } = string.Empty;
    public string Label { get; private set; } = string.Empty;
    public decimal TargetPercent { get; private set; }
    public decimal CurrentPercent { get; private set; }
    public string? Color { get; private set; }
    public int Order { get; private set; }

    private BrokerPartTarget()
    {
    }

    public static (DomainResult, BrokerPartTarget?) Create(
        Guid partId,
        Guid brokerId,
        Guid accountId,
        string bucketKey,
        string label,
        decimal targetPercent,
        decimal currentPercent,
        string? color,
        int order)
    {
        var key = bucketKey?.Trim() ?? string.Empty;
        var lbl = label?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(key) || key.Length > 40)
        {
            return (DomainResult.Failure(errors: [new Notification("bucketKey", "Invalid bucket key.", AssetErrorCode.InvalidParts)]), null);
        }

        if (string.IsNullOrEmpty(lbl) || lbl.Length > MaxLabelLength)
        {
            return (DomainResult.Failure(errors: [new Notification("label", $"Label must be between 1 and {MaxLabelLength} characters.", AssetErrorCode.InvalidParts)]), null);
        }

        var tp = decimal.Round(targetPercent, 2);
        var cp = decimal.Round(currentPercent, 2);
        if (tp < 0m || tp > 100m || cp < 0m || cp > 100m)
        {
            return (DomainResult.Failure(errors: [new Notification("targetPercent", "Percentages must be between 0 and 100.", AssetErrorCode.InvalidParts)]), null);
        }

        return (DomainResult.Success(), new BrokerPartTarget
        {
            Id = Guid.NewGuid(),
            PartId = partId,
            BrokerId = brokerId,
            AccountId = accountId,
            BucketKey = key,
            Label = lbl,
            TargetPercent = tp,
            CurrentPercent = cp,
            Color = !string.IsNullOrWhiteSpace(color) && color.Trim().Length == 7 && color.Trim()[0] == '#' ? color.Trim() : null,
            Order = order,
        });
    }
}

public static class BrokerPartSplitter
{
    /// <summary>
    /// Proportionally rescales part values to sum exactly to <paramref name="newBalance"/>.
    /// Remainder cents go to the largest part (ties broken by lowest Order).
    /// </summary>
    public static void RebalanceProportionally(IReadOnlyList<BrokerPart> parts, decimal newBalance, DateTime utcNow)
    {
        if (parts.Count == 0)
        {
            return;
        }

        var target = Math.Max(0m, decimal.Round(newBalance, 2));
        if (target == 0m)
        {
            foreach (var p in parts)
            {
                p.SetValue(0m, utcNow);
            }
            return;
        }

        var currentSum = parts.Sum(p => p.Value);
        if (currentSum <= 0m)
        {
            var receiver = parts.FirstOrDefault(p => p.Kind == BrokerPartKind.Free) ?? parts[0];
            foreach (var p in parts)
            {
                p.SetValue(p.Id == receiver.Id ? target : 0m, utcNow);
            }
            return;
        }

        var allocated = new Dictionary<Guid, decimal>(parts.Count);
        decimal sum = 0m;
        foreach (var p in parts)
        {
            var share = Math.Floor((p.Value / currentSum) * target * 100m) / 100m;
            allocated[p.Id] = share;
            sum += share;
        }

        var remainder = decimal.Round(target - sum, 2);
        if (remainder != 0m)
        {
            var largest = parts
                .OrderByDescending(p => p.Value)
                .ThenBy(p => p.Order)
                .First();
            allocated[largest.Id] = Math.Max(0m, allocated[largest.Id] + remainder);
        }

        foreach (var p in parts)
        {
            p.SetValue(allocated[p.Id], utcNow);
        }
    }
}
