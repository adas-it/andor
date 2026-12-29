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
}

public record GoalDetails(
    string Name,
    GoalKind Kind,
    decimal TargetAmount,
    DateOnly? Deadline,
    Guid? AboutAssetId,
    IReadOnlyCollection<Guid>? FundingAssetIds,
    string? Notes);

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

public sealed class Goal
{
    private readonly List<GoalFunding> _fundingAssets = [];

    private Goal()
    {
    }

    private Goal(Guid id, Guid accountId, GoalDetails details, DateTime utcNow)
    {
        Id = id;
        AccountId = accountId;
        Apply(details);
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public GoalKind Kind { get; private set; }
    public decimal TargetAmount { get; private set; }
    public DateOnly? Deadline { get; private set; }
    public Guid? AboutAssetId { get; private set; }
    public string? Notes { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public IReadOnlyCollection<GoalFunding> FundingAssets => _fundingAssets.AsReadOnly();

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

        Apply(details);
        UpdatedAt = utcNow;
        return DomainResult.Success();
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

    private void Apply(GoalDetails details)
    {
        Name = details.Name.Trim();
        Kind = details.Kind;
        TargetAmount = details.TargetAmount;
        Deadline = details.Deadline;
        AboutAssetId = details.AboutAssetId;
        Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes.Trim();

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

        if (details.TargetAmount <= 0m)
        {
            errors.Add(new Notification("targetAmount", "Target amount must be greater than zero.", GoalErrorCode.InvalidTargetAmount));
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }
}
