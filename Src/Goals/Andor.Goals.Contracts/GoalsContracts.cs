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

public record ProjectQuoteOutput(
    Guid Id,
    Guid GoalId,
    string GroupName,
    int Category,
    string Provider,
    string Title,
    decimal Amount,
    string? Currency,
    decimal? ConvertedAmount,
    int Status,
    string? Url,
    DateOnly? CancellationUntil,
    string? Pros,
    string? Cons,
    string? BookingCode,
    string? MetadataJson,
    Guid? LinkedTaskId,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record UpsertProjectQuoteRequest(
    string GroupName,
    int Category,
    string Provider,
    string Title,
    decimal Amount,
    string? Currency = null,
    decimal? ConvertedAmount = null,
    int Status = 1,
    string? Url = null,
    DateOnly? CancellationUntil = null,
    string? Pros = null,
    string? Cons = null,
    string? BookingCode = null,
    string? MetadataJson = null,
    Guid? LinkedTaskId = null);

public record SelectProjectQuoteRequest(Guid? LinkedTaskId = null, string? BookingCode = null);

public record TripItineraryItemOutput(
    Guid Id,
    Guid GoalId,
    int? DayNumber,
    int TimeSlot,
    string? StartTime,
    int SortOrder,
    int Kind,
    string Title,
    string? LocationName,
    string? MapUrl,
    string? Notes,
    decimal? EstimatedAmount,
    string? Currency,
    int BookingStatus,
    string? BookingCode,
    Guid? LinkedQuoteId,
    Guid? LinkedTaskId,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record UpsertTripItineraryItemRequest(
    int? DayNumber,
    int TimeSlot,
    string? StartTime,
    int SortOrder,
    int Kind,
    string Title,
    string? LocationName = null,
    string? MapUrl = null,
    string? Notes = null,
    decimal? EstimatedAmount = null,
    string? Currency = null,
    int BookingStatus = 2,
    string? BookingCode = null,
    Guid? LinkedQuoteId = null,
    Guid? LinkedTaskId = null);

public record ProjectChecklistItemOutput(
    Guid Id,
    Guid GoalId,
    int Category,
    string Title,
    string? AssigneeName,
    bool IsDone,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record UpsertProjectChecklistItemRequest(
    int Category,
    string Title,
    string? AssigneeName = null,
    bool IsDone = false,
    int SortOrder = 0);

public record ToggleProjectChecklistItemRequest(bool IsDone);

public record ProjectWorkspaceOutput(
    IReadOnlyList<ProjectQuoteOutput> Quotes,
    IReadOnlyList<TripItineraryItemOutput> Itinerary,
    IReadOnlyList<ProjectChecklistItemOutput> Checklist);
