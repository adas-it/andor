namespace Andor.Tasks.Contracts;

public record CreateTaskRequest(
    Guid AccountId,
    string Title,
    string? Note,
    DateOnly? DueDate,
    Guid? AssetId,
    Guid? GoalId,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId);

public record UpdateTaskRequest(
    Guid AccountId,
    string Title,
    string? Note,
    DateOnly? DueDate,
    Guid? AssetId,
    Guid? GoalId,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId);

/// <param name="MovementId">The movement of the account the task is about; null removes the link.</param>
public record LinkTaskMovementRequest(Guid? MovementId);

public record PlanningTaskOutput(
    Guid Id,
    Guid AccountId,
    string Title,
    string? Note,
    DateOnly? DueDate,
    DateTime? DoneAt,
    int Bucket,
    Guid? AssetId,
    Guid? GoalId,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId,
    Guid? ExpectedMovementId,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record TasksSummaryOutput(
    int OverdueCount,
    int Next30DaysCount,
    int LaterCount,
    int DoneCount,
    int? PlanLimit,
    IReadOnlyCollection<PlanningTaskOutput> Items);

public record TasksUsageOutput(Guid AccountId, int OpenCount, int? Limit);
