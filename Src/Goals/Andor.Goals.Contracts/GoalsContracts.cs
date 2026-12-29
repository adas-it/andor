namespace Andor.Goals.Contracts;

public record CreateGoalRequest(
    Guid AccountId,
    string Name,
    int Kind,
    decimal TargetAmount,
    DateOnly? Deadline,
    Guid? AboutAssetId,
    IReadOnlyCollection<Guid>? FundingAssetIds,
    string? Notes);

public record UpdateGoalRequest(
    Guid AccountId,
    string Name,
    int Kind,
    decimal TargetAmount,
    DateOnly? Deadline,
    Guid? AboutAssetId,
    IReadOnlyCollection<Guid>? FundingAssetIds,
    string? Notes);

public record GoalOutput(
    Guid Id,
    Guid AccountId,
    string Name,
    int Kind,
    decimal TargetAmount,
    decimal CurrentAmount,
    decimal ProgressPercent,
    decimal MonthlyNeeded,
    decimal PlannedMonthly,
    int PaceStatus,
    DateOnly? Deadline,
    DateOnly? ProjectedDate,
    Guid? AboutAssetId,
    IReadOnlyCollection<Guid> FundingAssetIds,
    string? Notes,
    DateTime? CompletedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool ProgressAvailable = true);

public record GoalsSummaryOutput(
    int ActiveCount,
    int CompletedCount,
    int OnTrackCount,
    int BehindCount,
    decimal TotalTarget,
    decimal TotalAccumulated,
    decimal TotalPlannedMonthly,
    int? PlanLimit,
    IReadOnlyCollection<GoalOutput> Items);

public record GoalMovementOutput(
    Guid Id,
    string Description,
    decimal Value,
    DateOnly Date,
    Guid SubCategoryId,
    string SubCategoryName,
    int Type);

public record GoalDetailOutput(
    GoalOutput Goal,
    IReadOnlyCollection<GoalMovementOutput> Movements);

public record GoalBatchLookupRequest(Guid AccountId, IReadOnlyCollection<Guid> Ids);

public record GoalBatchItemOutput(Guid Id, string Name, int Kind, decimal TargetAmount, DateTime? CompletedAt);

public record GoalsUsageOutput(Guid AccountId, int ActiveCount, int? Limit);
