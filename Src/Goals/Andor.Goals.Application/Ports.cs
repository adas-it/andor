using Andor.Foundation.Contracts.Results;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;

namespace Andor.Goals.Application;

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

public record CategoryLinkSummaryDto(
    Guid SubCategoryId,
    Guid? AssetId,
    Guid? GoalId,
    decimal? PlannedMonthlyAmount,
    decimal SubCategoryPlannedMonthly);

public record AssetSnapshotDto(
    Guid Id,
    string Name,
    int Type,
    decimal CurrentValue,
    decimal EstimatedValue,
    decimal? DebtBalance,
    bool Archived)
{
    private const int RealEstate = 2;
    private const int Vehicle = 3;
    private const int Business = 4;

    /// <summary>Money that can pay for a goal, unlike a house, a vehicle or a business.</summary>
    public bool HoldsMoney => Type is not (RealEstate or Vehicle or Business);
}

public interface IGoalRepository
{
    Task<IReadOnlyCollection<Goal>> GetByAccountAsync(Guid accountId, bool includeCompleted, CancellationToken ct);
    Task<Goal?> GetByIdAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<IReadOnlyCollection<Goal>> GetByIdsAsync(Guid accountId, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    Task<int> CountActiveAsync(Guid accountId, CancellationToken ct);
    Task AddAsync(Goal goal, CancellationToken ct);
    Task SaveChangesAsync(CancellationToken ct);
    void Remove(Goal goal);
}

public interface IAccountsGateway
{
    Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct);
    Task<IReadOnlyCollection<CategoryLinkSummaryDto>?> GetCategoryLinksAsync(Guid accountId, CancellationToken ct);
    Task<IReadOnlyCollection<GoalMovementOutput>?> GetGoalMovementsAsync(Guid accountId, Guid goalId, CancellationToken ct);
}

public interface IAssetsGateway
{
    Task<IReadOnlyDictionary<Guid, AssetSnapshotDto>?> GetAssetsBatchAsync(Guid accountId, IReadOnlyCollection<Guid> assetIds, CancellationToken ct);
}

public interface IGoalsService
{
    Task<ApplicationResult<GoalsSummaryOutput>> ListAsync(Guid accountId, bool includeCompleted, CancellationToken ct);
    Task<ApplicationResult<GoalDetailOutput>> GetByIdAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> CreateAsync(CreateGoalRequest request, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> UpdateAsync(Guid goalId, UpdateGoalRequest request, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> CompleteAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> ReopenAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<IReadOnlyCollection<GoalBatchItemOutput>>> BatchLookupAsync(GoalBatchLookupRequest request, CancellationToken ct);
    Task<ApplicationResult<GoalsUsageOutput>> GetUsageAsync(Guid accountId, CancellationToken ct);
}
