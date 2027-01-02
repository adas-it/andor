using System.Text.Json;
using System.Text.RegularExpressions;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Goals.Domain;

public enum GoalKind
{
    Save = 1,
    PayOffDebt = 2,
    Project = 3
}

public enum GoalPaceStatus
{
    OnTrack = 1,
    Almost = 2,
    Behind = 3,
    Completed = 4
}

public static class GoalErrorCode
{
    public static readonly DomainErrorCode InvalidName = DomainErrorCode.New(6_101);
    public static readonly DomainErrorCode InvalidTargetAmount = DomainErrorCode.New(6_102);
    public static readonly DomainErrorCode PlanLimitReached = DomainErrorCode.New(6_103);
    public static readonly DomainErrorCode NotFound = DomainErrorCode.New(6_104);
    public static readonly DomainErrorCode Forbidden = DomainErrorCode.New(6_105);
    public static readonly DomainErrorCode SharedFundingAsset = DomainErrorCode.New(6_106);
    public static readonly DomainErrorCode ProgressUnavailable = DomainErrorCode.New(6_107);
    public static readonly DomainErrorCode InvalidColor = DomainErrorCode.New(6_108);
    public static readonly DomainErrorCode InvalidCoverScene = DomainErrorCode.New(6_109);
    public static readonly DomainErrorCode InvalidPriority = DomainErrorCode.New(6_110);
    public static readonly DomainErrorCode InvalidDetails = DomainErrorCode.New(6_111);
    public static readonly DomainErrorCode InvalidNote = DomainErrorCode.New(6_112);
    public static readonly DomainErrorCode NoteNotFound = DomainErrorCode.New(6_113);
    public static readonly DomainErrorCode InvalidCover = DomainErrorCode.New(6_114);
    public static readonly DomainErrorCode CoverNotFound = DomainErrorCode.New(6_115);
    public static readonly DomainErrorCode ConcurrencyConflict = DomainErrorCode.New(6_116);
    public static readonly DomainErrorCode InvalidDates = DomainErrorCode.New(6_117);
    public static readonly DomainErrorCode InvalidPeople = DomainErrorCode.New(6_118);
    public static readonly DomainErrorCode InvalidQuote = DomainErrorCode.New(6_119);
    public static readonly DomainErrorCode QuoteNotFound = DomainErrorCode.New(6_120);
    public static readonly DomainErrorCode InvalidItineraryItem = DomainErrorCode.New(6_121);
    public static readonly DomainErrorCode ItineraryItemNotFound = DomainErrorCode.New(6_122);
    public static readonly DomainErrorCode InvalidChecklistItem = DomainErrorCode.New(6_123);
    public static readonly DomainErrorCode ChecklistItemNotFound = DomainErrorCode.New(6_124);
}

public sealed record GoalDetailField(string Label, string Value);

public sealed record GoalAppearance(
    string? Color = null,
    byte? CoverScene = null,
    byte? Priority = null,
    bool? IsFavorite = null,
    Guid? ResponsibleUserId = null,
    bool ResponsibleUserIdSpecified = false);

public record GoalDetails(
    string Name,
    GoalKind Kind,
    decimal TargetAmount,
    DateOnly? Deadline,
    Guid? AboutAssetId,
    IReadOnlyCollection<Guid>? FundingAssetIds,
    string? Notes,
    DateOnly? StartDate = null,
    int? People = null,
    string? TemplateKey = null,
    string? Color = null,
    byte? CoverScene = null,
    byte? Priority = null,
    bool? IsFavorite = null,
    Guid? ResponsibleUserId = null,
    IReadOnlyList<GoalDetailField>? Details = null);

public sealed class GoalFunding
{
    private GoalFunding()
    {
    }

    public GoalFunding(Guid goalId, Guid assetId)
    {
        GoalId = goalId;
        AssetId = assetId;
    }

    public Guid GoalId { get; private set; }
    public Guid AssetId { get; private set; }
}

public sealed class GoalNote
{
    private GoalNote()
    {
    }

    public GoalNote(Guid id, Guid goalId, Guid accountId, Guid userId, DateOnly date, string text, DateTime utcNow)
    {
        Id = id;
        GoalId = goalId;
        AccountId = accountId;
        UserId = userId;
        Date = date;
        Text = text;
        CreatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid GoalId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid UserId { get; private set; }
    public DateOnly Date { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
}

public sealed partial class Goal
{
    private static readonly JsonSerializerOptions DetailsJsonOptions = new(JsonSerializerDefaults.Web);

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColorRegex();

    private readonly List<GoalFunding> _fundingAssets = [];
    private readonly List<GoalNote> _notesList = [];

    private Goal()
    {
    }

    private Goal(Guid id, Guid accountId, GoalDetails details, DateTime utcNow)
    {
        Id = id;
        AccountId = accountId;
        Apply(details, isCreate: true);
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public GoalKind Kind { get; private set; }
    public decimal TargetAmount { get; private set; }
    public DateOnly? StartDate { get; private set; }
    public DateOnly? Deadline { get; private set; }
    public int? People { get; private set; }
    public Guid? AboutAssetId { get; private set; }
    public string? Notes { get; private set; }
    public string? TemplateKey { get; private set; }
    public string? Color { get; private set; }
    public byte CoverScene { get; private set; }
    public string? CoverBlobName { get; private set; }
    public byte Priority { get; private set; } = 3;
    public bool IsFavorite { get; private set; }
    public Guid? ResponsibleUserId { get; private set; }
    public string? DetailsJson { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public DateTime? CompletedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public IReadOnlyCollection<GoalFunding> FundingAssets => _fundingAssets.AsReadOnly();
    public IReadOnlyCollection<GoalNote> NotesList => _notesList.AsReadOnly();

    public IReadOnlyList<GoalDetailField> GetDetails()
    {
        if (string.IsNullOrWhiteSpace(DetailsJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<GoalDetailField>>(DetailsJson, DetailsJsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static (DomainResult Result, Goal? Goal) Create(
        Guid accountId,
        GoalDetails details,
        DateTime utcNow,
        int? activeLimit = null,
        int currentActiveCount = 0)
    {
        if (activeLimit.HasValue && currentActiveCount >= activeLimit.Value)
        {
            return (DomainResult.Failure(errors: [new Notification("goals.max", $"Active goals limit ({activeLimit.Value}) reached for your current plan.", GoalErrorCode.PlanLimitReached)]), null);
        }

        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return (validation, null);
        }

        var goal = new Goal(Guid.NewGuid(), accountId, details, utcNow);
        return (DomainResult.Success(), goal);
    }

    public DomainResult Update(GoalDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return validation;
        }

        Apply(details, isCreate: false);
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public DomainResult UpdateAppearance(GoalAppearance appearance, DateTime utcNow)
    {
        var errors = new List<Notification>();
        if (appearance.Color is not null && !string.IsNullOrWhiteSpace(appearance.Color) && !HexColorRegex().IsMatch(appearance.Color.Trim()))
        {
            errors.Add(new Notification("color", "Color must be a #rrggbb hex string.", GoalErrorCode.InvalidColor));
        }

        if (appearance.CoverScene.HasValue && appearance.CoverScene.Value > 3)
        {
            errors.Add(new Notification("coverScene", "Cover scene must be between 0 and 3.", GoalErrorCode.InvalidCoverScene));
        }

        if (appearance.Priority.HasValue && (appearance.Priority.Value < 1 || appearance.Priority.Value > 5))
        {
            errors.Add(new Notification("priority", "Priority must be between 1 and 5.", GoalErrorCode.InvalidPriority));
        }

        if (errors.Count > 0)
        {
            return DomainResult.Failure(errors: errors);
        }

        if (appearance.Color is not null)
        {
            Color = string.IsNullOrWhiteSpace(appearance.Color) ? null : appearance.Color.Trim();
        }

        if (appearance.CoverScene.HasValue)
        {
            CoverScene = appearance.CoverScene.Value;
        }

        if (appearance.Priority.HasValue)
        {
            Priority = appearance.Priority.Value;
        }

        if (appearance.IsFavorite.HasValue)
        {
            IsFavorite = appearance.IsFavorite.Value;
        }

        if (appearance.ResponsibleUserIdSpecified)
        {
            ResponsibleUserId = appearance.ResponsibleUserId;
        }

        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void SetCover(string blobName, DateTime utcNow)
    {
        CoverBlobName = blobName;
        UpdatedAt = utcNow;
    }

    public void ClearCover(DateTime utcNow)
    {
        CoverBlobName = null;
        UpdatedAt = utcNow;
    }

    public (DomainResult Result, GoalNote? Note) CreateNote(Guid userId, DateOnly date, string text, DateTime utcNow)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 1000)
        {
            return (DomainResult.Failure(errors: [new Notification("text", "Note text is required and must be at most 1000 characters.", GoalErrorCode.InvalidNote)]), null);
        }

        var note = new GoalNote(Guid.NewGuid(), Id, AccountId, userId, date, trimmed, utcNow);
        _notesList.Add(note);
        UpdatedAt = utcNow;
        return (DomainResult.Success(), note);
    }

    public void Complete(DateTime utcNow)
    {
        CompletedAt ??= utcNow;
        UpdatedAt = utcNow;
    }

    public DomainResult Reopen(DateTime utcNow, int? activeLimit = null, int currentActiveCount = 0)
    {
        if (CompletedAt is not null && activeLimit.HasValue && currentActiveCount >= activeLimit.Value)
        {
            return DomainResult.Failure(errors: [new Notification("goals.max", $"Active goals limit ({activeLimit.Value}) reached for your current plan.", GoalErrorCode.PlanLimitReached)]);
        }

        CompletedAt = null;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public (decimal ProgressPercent, decimal MonthlyNeeded, GoalPaceStatus PaceStatus, DateOnly? ProjectedDate) ComputeProgress(
        decimal currentAmount,
        decimal plannedMonthly,
        DateOnly today)
    {
        var clampedCurrent = Math.Max(0m, currentAmount);
        var progressPercent = TargetAmount <= 0m
            ? 100m
            : Math.Min(100m, Math.Round(clampedCurrent / TargetAmount * 100m, 2));

        var remaining = Math.Max(0m, TargetAmount - clampedCurrent);
        var monthlyNeeded = 0m;
        if (remaining > 0m && Deadline.HasValue)
        {
            var months = Math.Max(1, (Deadline.Value.Year - today.Year) * 12 + (Deadline.Value.Month - today.Month));
            monthlyNeeded = Math.Round(remaining / months, 2);
        }

        GoalPaceStatus pace;
        if (CompletedAt is not null || remaining <= 0m)
        {
            pace = GoalPaceStatus.Completed;
        }
        else if (monthlyNeeded <= 0m)
        {
            pace = plannedMonthly > 0m ? GoalPaceStatus.OnTrack : GoalPaceStatus.Behind;
        }
        else
        {
            var ratio = plannedMonthly / monthlyNeeded;
            if (ratio >= 1.0m)
                pace = GoalPaceStatus.OnTrack;
            else if (ratio >= 0.8m)
                pace = GoalPaceStatus.Almost;
            else
                pace = GoalPaceStatus.Behind;
        }

        DateOnly? projectedDate = null;
        if (remaining <= 0m)
        {
            projectedDate = today;
        }
        else if (plannedMonthly > 0m)
        {
            var monthsToGoal = (int)Math.Ceiling(remaining / plannedMonthly);
            if (monthsToGoal <= 1200)
            {
                projectedDate = today.AddMonths(monthsToGoal);
            }
        }

        return (progressPercent, monthlyNeeded, pace, projectedDate);
    }

    private void Apply(GoalDetails details, bool isCreate)
    {
        Name = details.Name.Trim();
        Kind = details.Kind;
        TargetAmount = details.TargetAmount;
        StartDate = details.StartDate;
        Deadline = details.Deadline;
        People = details.People;
        AboutAssetId = details.AboutAssetId;
        Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes.Trim();

        if (isCreate || details.TemplateKey is not null)
        {
            TemplateKey = string.IsNullOrWhiteSpace(details.TemplateKey) ? null : details.TemplateKey.Trim();
        }

        if (isCreate || details.Color is not null)
        {
            Color = string.IsNullOrWhiteSpace(details.Color) ? null : details.Color.Trim();
        }

        if (details.CoverScene.HasValue)
        {
            CoverScene = details.CoverScene.Value;
        }

        if (details.Priority.HasValue)
        {
            Priority = details.Priority.Value;
        }

        if (details.IsFavorite.HasValue)
        {
            IsFavorite = details.IsFavorite.Value;
        }

        if (isCreate || details.ResponsibleUserId.HasValue)
        {
            ResponsibleUserId = details.ResponsibleUserId;
        }

        if (details.Details is not null)
        {
            var cleaned = details.Details
                .Where(d => !string.IsNullOrWhiteSpace(d.Label))
                .Select(d => new GoalDetailField(d.Label.Trim(), (d.Value ?? string.Empty).Trim()))
                .ToList();
            DetailsJson = cleaned.Count > 0 ? JsonSerializer.Serialize(cleaned, DetailsJsonOptions) : null;
        }

        var desiredAssetIds = (details.FundingAssetIds ?? [])
            .Where(x => x != Guid.Empty)
            .ToHashSet();

        _fundingAssets.RemoveAll(f => !desiredAssetIds.Contains(f.AssetId));
        var existingAssetIds = _fundingAssets.Select(f => f.AssetId).ToHashSet();
        foreach (var assetId in desiredAssetIds)
        {
            if (!existingAssetIds.Contains(assetId))
            {
                _fundingAssets.Add(new GoalFunding(Id, assetId));
            }
        }
    }

    private static DomainResult Validate(GoalDetails details)
    {
        var errors = new List<Notification>();
        if (string.IsNullOrWhiteSpace(details.Name) || details.Name.Trim().Length > 120)
        {
            errors.Add(new Notification("name", "Name is required and must be at most 120 characters.", GoalErrorCode.InvalidName));
        }

        if (details.Kind == GoalKind.Project)
        {
            if (details.TargetAmount < 0m)
            {
                errors.Add(new Notification("targetAmount", "Project budget cannot be negative.", GoalErrorCode.InvalidTargetAmount));
            }
        }
        else if (details.TargetAmount <= 0m)
        {
            errors.Add(new Notification("targetAmount", "Target amount must be greater than zero.", GoalErrorCode.InvalidTargetAmount));
        }

        if (details.StartDate.HasValue && details.Deadline.HasValue && details.StartDate.Value > details.Deadline.Value)
        {
            errors.Add(new Notification("startDate", "Start date must be on or before end date.", GoalErrorCode.InvalidDates));
        }

        if (details.People.HasValue && (details.People.Value < 1 || details.People.Value > 500))
        {
            errors.Add(new Notification("people", "People must be between 1 and 500.", GoalErrorCode.InvalidPeople));
        }

        if (details.TemplateKey is not null && details.TemplateKey.Trim().Length > 30)
        {
            errors.Add(new Notification("templateKey", "Template key must be at most 30 characters.", GoalErrorCode.InvalidDetails));
        }

        if (!string.IsNullOrWhiteSpace(details.Color) && !HexColorRegex().IsMatch(details.Color.Trim()))
        {
            errors.Add(new Notification("color", "Color must be a #rrggbb hex string.", GoalErrorCode.InvalidColor));
        }

        if (details.CoverScene.HasValue && details.CoverScene.Value > 3)
        {
            errors.Add(new Notification("coverScene", "Cover scene must be between 0 and 3.", GoalErrorCode.InvalidCoverScene));
        }

        if (details.Priority.HasValue && (details.Priority.Value < 1 || details.Priority.Value > 5))
        {
            errors.Add(new Notification("priority", "Priority must be between 1 and 5.", GoalErrorCode.InvalidPriority));
        }

        if (details.Details is not null)
        {
            if (details.Details.Count > 20)
            {
                errors.Add(new Notification("details", "At most 20 detail fields are allowed.", GoalErrorCode.InvalidDetails));
            }
            else if (details.Details.Any(d =>
                string.IsNullOrWhiteSpace(d.Label) || d.Label.Trim().Length > 60 || (d.Value ?? string.Empty).Trim().Length > 200))
            {
                errors.Add(new Notification("details", "Each detail field must have a label (<= 60 chars) and value (<= 200 chars).", GoalErrorCode.InvalidDetails));
            }
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }
}
