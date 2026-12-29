namespace Andor.Goals.Contracts;

public record GoalDetailFieldDto(string Label, string Value);

public record GoalNoteOutput(Guid Id, Guid UserId, DateOnly Date, string Text, DateTime CreatedAt);

public record CreateGoalNoteRequest(string Text, DateOnly? Date = null);

public record UpdateGoalAppearanceRequest(
    string? Color = null,
    byte? CoverScene = null,
    byte? Priority = null,
    bool? IsFavorite = null,
    Guid? ResponsibleUserId = null,
    bool ResponsibleUserIdSpecified = false);

public sealed record GoalCoverDownloadOutput(Stream Content, string ContentType, string FileName);

public record CreateGoalRequest(
    Guid AccountId,
    string Name,
    int Kind,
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
    IReadOnlyList<GoalDetailFieldDto>? Details = null);

public record UpdateGoalRequest(
    Guid AccountId,
    string Name,
    int Kind,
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
    IReadOnlyList<GoalDetailFieldDto>? Details = null,
    string? RowVersion = null);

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
    bool ProgressAvailable = true,
    DateOnly? StartDate = null,
    int? People = null,
    string? TemplateKey = null,
    string? Color = null,
    byte CoverScene = 0,
    bool HasCover = false,
    byte Priority = 3,
    bool IsFavorite = false,
    Guid? ResponsibleUserId = null,
    IReadOnlyList<GoalDetailFieldDto>? Details = null,
    IReadOnlyList<GoalNoteOutput>? NotesList = null,
    string? RowVersion = null);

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

public record GoalBatchItemOutput(
    Guid Id,
    string Name,
    int Kind,
    decimal TargetAmount,
    DateTime? CompletedAt,
    DateOnly? StartDate = null,
    DateOnly? Deadline = null,
    string? Color = null,
    byte CoverScene = 0,
    string? TemplateKey = null);

public record GoalsUsageOutput(Guid AccountId, int ActiveCount, int? Limit);
