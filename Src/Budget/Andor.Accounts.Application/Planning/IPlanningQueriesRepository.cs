using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Application.Planning;

public interface IPlanningQueriesRepository
{
    Task<List<AssetMovementsSummaryOutput>> GetAssetMovementSummariesAsync(
        AccountId accountId, int year, IReadOnlyList<AssetMovementQueryItem> assets, CancellationToken cancellationToken);

    Task<List<FinancialMovement>> GetAssetMovementsAsync(
        AccountId accountId, Guid assetId, CancellationToken cancellationToken);

    Task<int> LinkMovementsToAssetAsync(
        AccountId accountId, Guid assetId, IReadOnlyList<Guid> movementIds, AssetMovementRole role, CancellationToken cancellationToken);

    Task<int> UnlinkMovementsFromAssetAsync(
        AccountId accountId, Guid assetId, IReadOnlyList<Guid> movementIds, CancellationToken cancellationToken);

    Task<List<FinancialMovement>> SearchMovementsForPlanningAsync(
        AccountId accountId, string? query, int? year, int? month, bool unlinkedOnly, CancellationToken cancellationToken);

    Task<List<FinancialMovement>> GetGoalMovementsAsync(
        AccountId accountId, Guid goalId, CancellationToken cancellationToken);

    Task<Guid?> GetFirstActivePaymentMethodIdAsync(AccountId accountId, CancellationToken cancellationToken);

    Task<Guid?> GetFirstActiveNonCreditPaymentMethodIdAsync(AccountId accountId, CancellationToken cancellationToken);

    Task<bool> IsActiveNonCreditPaymentMethodAsync(AccountId accountId, Guid paymentMethodId, CancellationToken cancellationToken);

    Task ClearAssetReferencesAsync(AccountId accountId, Guid assetId, CancellationToken cancellationToken);

    Task ClearGoalReferencesAsync(AccountId accountId, Guid goalId, CancellationToken cancellationToken);

    Task<List<UnassignedTaskAssetMovement>> GetUnassignedTaskAssetMovementsAsync(CancellationToken cancellationToken);

    Task<int> AssignRoleToTaskMovementsAsync(IReadOnlyCollection<Guid> movementIds, AssetMovementRole role, CancellationToken cancellationToken);

    Task<FinancialMovement?> GetMovementForPlanningAsync(AccountId accountId, Guid movementId, CancellationToken cancellationToken);

    Task<FinancialMovement?> FindMatchingExpenseMovementAsync(
        AccountId accountId, decimal amount, DateOnly dueDate, Guid subCategoryId, CancellationToken cancellationToken);

    Task LinkExistingMovementToTaskAsync(
        AccountId accountId, Guid movementId, Guid planningTaskId, Guid? assetId, AssetMovementRole? assetRole, Guid? goalId, CancellationToken cancellationToken);

    Task UnlinkMovementFromTaskAsync(AccountId accountId, Guid movementId, CancellationToken cancellationToken);
}

public sealed record UnassignedTaskAssetMovement(Guid MovementId, AccountId AccountId, Guid AssetId);
