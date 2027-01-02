using Andor.Foundation.Contracts.Results;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;

namespace Andor.Tasks.Application;

public record PlanningAccessDto(
    Guid AccountId,
    bool IsMember,
    bool CanView,
    bool CanEdit,
    Guid BillingOwnerId,
    string Currency,
    int? AssetsMax,
    int? GoalsMax,
    int? TasksMax);

public record CreateExpectedMovementCommand(
    Guid SubCategoryId,
    decimal Value,
    DateOnly Date,
    string Description,
    Guid? PaymentMethodId,
    Guid? AssetId,
    Guid? GoalId,
    Guid? PlanningTaskId = null,
    bool Paid = false,
    Guid? PaidByUserId = null);

public record UpdateExpectedMovementCommand(
    Guid SubCategoryId,
    decimal Value,
    DateOnly Date,
    string Description,
    Guid? PaymentMethodId,
    Guid? AssetId,
    Guid? GoalId);

public record RealizeExpectedMovementCommand(
    decimal Amount,
    DateOnly Date,
    Guid? PaidByUserId,
    Guid? PlanningTaskId,
    Guid? AssetId,
    Guid? GoalId);

public record RevertExpectedMovementCommand(
    bool UnlinkOnly,
    decimal? ExpectedAmount,
    DateOnly? ExpectedDate);

/// <summary>A realized movement linked to a project. <c>Type</c> is the Accounts movement type key.</summary>
public record ProjectMovementDto(Guid Id, decimal Value, int Type)
{
    private const int MoneyDeposit = 1;

    /// <summary>What it adds to the cost of the project: money that comes back (a refund) lowers it.</summary>
    public decimal Cost => Type == MoneyDeposit ? -Math.Abs(Value) : Math.Abs(Value);
}

public interface ITaskRepository
{
    Task<IReadOnlyCollection<PlanningTask>> GetByAccountAsync(Guid accountId, string? status, Guid? assetId, Guid? goalId, CancellationToken ct);
    Task<IReadOnlyCollection<PlanningTask>> GetAllByAccountAsync(Guid accountId, CancellationToken ct);
    Task<PlanningTask?> GetByIdAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<PlanningTask?> GetByExpectedMovementIdAsync(Guid accountId, Guid movementId, CancellationToken ct);
    Task<PlanningTask?> GetNextOccurrenceAsync(Guid accountId, Guid previousTaskId, CancellationToken ct);

    /// <summary>Open tasks of any account whose reminder is due, oldest first.</summary>
    Task<IReadOnlyCollection<PlanningTask>> GetDueRemindersAsync(DateTime utcNow, int take, CancellationToken ct);

    /// <summary>Tasks of the account that the person is responsible for or is reminded of.</summary>
    Task<IReadOnlyCollection<PlanningTask>> GetByMemberAsync(Guid accountId, Guid userId, CancellationToken ct);
    Task<int> CountOpenAsync(Guid accountId, CancellationToken ct);
    Task AddAsync(PlanningTask task, CancellationToken ct);
    Task AddRangeAsync(IEnumerable<PlanningTask> tasks, CancellationToken ct);
    Task<bool> TrySaveChangesAsync(CancellationToken ct);
    Task SaveChangesAsync(CancellationToken ct);
    void SetOriginalRowVersion(PlanningTask task, byte[] rowVersion);
    void Remove(PlanningTask task);

    // Reservations
    Task<decimal> GetReservationBalanceAsync(Guid accountId, PlanSubjectType subjectType, Guid subjectId, CancellationToken ct);
    Task<Dictionary<(PlanSubjectType SubjectType, Guid SubjectId), decimal>> GetReservationBalancesAsync(Guid accountId, CancellationToken ct);
    Task AddReservationAsync(PlanReservation reservation, CancellationToken ct);
    Task RemoveReservationsBySubjectAsync(Guid accountId, PlanSubjectType subjectType, Guid subjectId, CancellationToken ct);

    // Templates
    Task<IReadOnlyCollection<PlanTemplate>> GetTemplatesAsync(Guid accountId, CancellationToken ct);
    Task<PlanTemplate?> GetTemplateByIdAsync(Guid accountId, Guid templateId, CancellationToken ct);
    Task AddTemplateAsync(PlanTemplate template, CancellationToken ct);
    void RemoveTemplate(PlanTemplate template);
}

public interface IAccountsGateway
{
    Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct);
    Task<Guid?> CreateExpectedMovementAsync(Guid accountId, CreateExpectedMovementCommand command, CancellationToken ct);
    Task<bool> UpdateExpectedMovementAsync(Guid accountId, Guid movementId, UpdateExpectedMovementCommand command, CancellationToken ct);
    Task<bool> RealizeExpectedMovementAsync(Guid accountId, Guid movementId, RealizeExpectedMovementCommand command, CancellationToken ct);
    Task<bool> RevertExpectedMovementAsync(Guid accountId, Guid movementId, RevertExpectedMovementCommand command, CancellationToken ct);
    Task<bool> DeleteExpectedMovementAsync(Guid accountId, Guid movementId, CancellationToken ct);
    Task<TaskMovementMatchOutput?> FindMatchingMovementAsync(Guid accountId, decimal amount, DateOnly dueDate, Guid subCategoryId, CancellationToken ct);
    /// <summary>True when the user is a member of the account, asked with the caller's token.</summary>
    Task<bool> IsMemberAsync(Guid accountId, Guid userId, CancellationToken ct);
    Task<bool> MovementExistsAsync(Guid accountId, Guid movementId, CancellationToken ct);

    /// <summary>The realized movements linked to a project; null when Accounts does not answer.</summary>
    Task<IReadOnlyCollection<ProjectMovementDto>?> GetProjectMovementsAsync(Guid accountId, Guid goalId, CancellationToken ct);
}

public interface IAssetsGateway
{
    Task<Dictionary<(PlanSubjectType SubjectType, Guid SubjectId), decimal>> GetLinkedPartTotalsBySubjectAsync(
        Guid accountId, CancellationToken ct);
}

public interface ITasksService
{
    Task<ApplicationResult<TasksSummaryOutput>> ListAsync(Guid accountId, string? status, Guid? assetId, Guid? goalId, DateOnly? clientToday, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> GetByIdAsync(Guid accountId, Guid taskId, DateOnly? clientToday, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> CreateAsync(CreateTaskRequest request, Guid actorUserId, CancellationToken ct);
    Task<ApplicationResult<CreateTasksBatchOutput>> CreateBatchAsync(Guid accountId, CreateTasksBatchRequest request, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> UpdateAsync(Guid taskId, UpdateTaskRequest request, Guid actorUserId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> LinkMovementAsync(Guid accountId, Guid taskId, Guid? movementId, CancellationToken ct);
    Task<ApplicationResult<TaskMovementMatchOutput?>> MatchMovementAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<ApplicationResult<PayTaskOutput>> PayAsync(Guid accountId, Guid taskId, PayTaskRequest request, Guid actorUserId, CancellationToken ct);
    Task<ApplicationResult<UndoPaymentOutput>> UndoPaymentAsync(Guid accountId, Guid taskId, Guid actorUserId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> RecreateMovementAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> CompleteAsync(Guid accountId, Guid taskId, Guid actorUserId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> ReopenAsync(Guid accountId, Guid taskId, Guid actorUserId, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<ApplicationResult<TasksUsageOutput>> GetUsageAsync(Guid accountId, CancellationToken ct);

    // Plan summaries, calendar, reservations, templates
    Task<ApplicationResult<IReadOnlyList<PlanSummaryOutput>>> GetPlanSummariesAsync(
        Guid accountId, int? subjectType, IReadOnlyList<Guid>? ids, DateOnly? clientToday, CancellationToken ct);
    Task<ApplicationResult<IReadOnlyList<PlanCalendarMonthOutput>>> GetPlanCalendarAsync(
        Guid accountId, int months, DateOnly? clientToday, CancellationToken ct);
    Task<ApplicationResult<PlanSummaryOutput>> AddReservationAsync(
        Guid accountId, int subjectType, Guid subjectId, CreateReservationRequest request, Guid actorUserId, DateOnly? clientToday, CancellationToken ct);
    Task<ApplicationResult<IReadOnlyList<PlanTemplateOutput>>> ListTemplatesAsync(Guid accountId, CancellationToken ct);
    Task<ApplicationResult<PlanTemplateOutput>> CreateTemplateAsync(Guid accountId, CreatePlanTemplateRequest request, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteTemplateAsync(Guid accountId, Guid templateId, CancellationToken ct);

    // Event-driven movement sync (idempotent, never calls Accounts back)
    Task SyncMovementChangedAsync(Guid accountId, Guid movementId, bool accomplished, decimal amount, DateOnly date, Guid actorUserId, CancellationToken ct);
    Task SyncMovementRemovedAsync(Guid accountId, Guid movementId, CancellationToken ct);

    // Event-driven: someone left the account (idempotent)
    Task OnMemberRemovedAsync(Guid accountId, Guid userId, CancellationToken ct);

    // Event-driven subject deletion cleanup (B-07)
    Task OnSubjectDeletedAsync(Guid accountId, PlanSubjectType subjectType, Guid subjectId, CancellationToken ct);
}
