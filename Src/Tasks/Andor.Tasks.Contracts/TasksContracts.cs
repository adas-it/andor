namespace Andor.Tasks.Contracts;

public record AlreadyPaidTaskInput(
    decimal Amount,
    DateOnly Date,
    Guid? PaidByUserId = null);

/// <summary>"Remind me": days before the due date, local time and IANA time zone; without a text the task's title is sent.</summary>
public record TaskReminderDto(
    int DaysBefore,
    TimeOnly Time,
    string TimeZone,
    string? Text = null);

public record CreateTaskRequest(
    Guid AccountId,
    string Title,
    string? Note,
    DateOnly? DueDate,
    Guid? AssetId,
    Guid? GoalId,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId,
    decimal? UnitAmount = null,
    decimal? Quantity = null,
    int Repeat = 0,
    DateOnly? RepeatUntil = null,
    Guid? ResponsibleUserId = null,
    AlreadyPaidTaskInput? Paid = null,
    TaskReminderDto? Reminder = null);

public record UpdateTaskRequest(
    Guid AccountId,
    string Title,
    string? Note,
    DateOnly? DueDate,
    Guid? AssetId,
    Guid? GoalId,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId,
    decimal? UnitAmount = null,
    decimal? Quantity = null,
    int Repeat = 0,
    DateOnly? RepeatUntil = null,
    Guid? ResponsibleUserId = null,
    decimal? PaidAmount = null,
    DateOnly? PaidOn = null,
    string? RowVersion = null,
    TaskReminderDto? Reminder = null);

public record BatchTaskItemRequest(
    string Title,
    string? Note,
    DateOnly? DueDate,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId,
    decimal? UnitAmount = null,
    decimal? Quantity = null,
    int Repeat = 0,
    DateOnly? RepeatUntil = null,
    Guid? ResponsibleUserId = null);

public record CreateTasksBatchRequest(
    int SubjectType,
    Guid SubjectId,
    IReadOnlyList<BatchTaskItemRequest> Tasks);

public record CreateTasksBatchOutput(
    IReadOnlyCollection<PlanningTaskOutput> Items,
    int? Remaining = null);

public record PayTaskRequest(
    decimal Amount,
    DateOnly Date,
    Guid? PaidByUserId = null,
    Guid? ExistingMovementId = null,
    string? RowVersion = null);

public record PayTaskOutput(
    PlanningTaskOutput Task,
    PlanningTaskOutput? NextTask = null);

public record UndoPaymentOutput(
    PlanningTaskOutput Task,
    Guid? RemovedNextTaskId = null);

public record TaskMovementMatchOutput(
    Guid MovementId,
    string Name,
    decimal Amount,
    DateOnly Date,
    Guid? UserId);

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
    DateTime UpdatedAt,
    decimal? UnitAmount = null,
    decimal Quantity = 1m,
    int Repeat = 0,
    DateOnly? RepeatUntil = null,
    byte? AnchorDay = null,
    Guid? PreviousTaskId = null,
    Guid? ResponsibleUserId = null,
    decimal? PaidAmount = null,
    DateOnly? PaidOn = null,
    Guid? PaidByUserId = null,
    decimal PaidFromReserve = 0m,
    bool LinkedExistingMovement = false,
    string MovementState = "none",
    string? RowVersion = null,
    TaskReminderDto? Reminder = null,
    Guid? ReminderUserId = null,
    DateTime? RemindAtUtc = null);

public record TasksSummaryOutput(
    int OverdueCount,
    int Next30DaysCount,
    int LaterCount,
    int DoneCount,
    int? PlanLimit,
    IReadOnlyCollection<PlanningTaskOutput> Items);

public record TasksUsageOutput(Guid AccountId, int OpenCount, int? Limit);

public record PlanSavedBreakdownOutput(decimal OnAccount, decimal LinkedParts);

public record PlanMonthlySavingOutput(
    decimal Amount,
    int Deposits,
    DateOnly? DueDate,
    Guid? TaskId,
    decimal Needed);

public record PlanSummaryOutput(
    int SubjectType,
    Guid SubjectId,
    DateOnly PeriodEnd,
    decimal ToPay,
    decimal Paid,
    decimal Total,
    PlanSavedBreakdownOutput Saved,
    decimal Missing,
    PlanMonthlySavingOutput Monthly,
    int TasksDone,
    int TasksTotal,
    Guid? NextTaskId,
    Guid? NextBillId,
    string Status,
    IReadOnlyList<string> Warnings);

public record PlanCalendarMonthOutput(string Month, decimal Assets, decimal Projects);

public record CreateReservationRequest(decimal Amount, DateOnly? Date = null);

public record PlanTemplateTaskDto(
    string Title,
    decimal? UnitAmount,
    decimal Quantity,
    int Repeat,
    int DaysFromReference,
    Guid? SubCategoryId);

public record CreatePlanTemplateRequest(
    string Name,
    int Kind,
    string TemplateKey,
    string Color,
    IReadOnlyList<PlanTemplateTaskDto> Tasks);

public record PlanTemplateOutput(
    Guid Id,
    Guid AccountId,
    string Name,
    int Kind,
    string TemplateKey,
    string Color,
    IReadOnlyList<PlanTemplateTaskDto> Tasks,
    DateTime CreatedAt);
