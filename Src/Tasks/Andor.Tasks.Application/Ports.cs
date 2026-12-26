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
    Guid? GoalId);

public interface ITaskRepository
{
    Task<IReadOnlyCollection<PlanningTask>> GetByAccountAsync(Guid accountId, string? status, Guid? assetId, Guid? goalId, CancellationToken ct);
    Task<PlanningTask?> GetByIdAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<int> CountOpenAsync(Guid accountId, CancellationToken ct);
    Task AddAsync(PlanningTask task, CancellationToken ct);
    Task SaveChangesAsync(CancellationToken ct);
    void Remove(PlanningTask task);
}

public interface IAccountsGateway
{
    Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct);
    Task<Guid?> CreateExpectedMovementAsync(Guid accountId, CreateExpectedMovementCommand command, CancellationToken ct);
    Task<bool> MovementExistsAsync(Guid accountId, Guid movementId, CancellationToken ct);
}

public interface ITasksService
{
    Task<ApplicationResult<TasksSummaryOutput>> ListAsync(Guid accountId, string? status, Guid? assetId, Guid? goalId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> GetByIdAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> CreateAsync(CreateTaskRequest request, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> UpdateAsync(Guid taskId, UpdateTaskRequest request, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> LinkMovementAsync(Guid accountId, Guid taskId, Guid? movementId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> CompleteAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<ApplicationResult<PlanningTaskOutput>> ReopenAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid taskId, CancellationToken ct);
    Task<ApplicationResult<TasksUsageOutput>> GetUsageAsync(Guid accountId, CancellationToken ct);
}
