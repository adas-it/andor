using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Application.Planning;

public interface IPlanningQueriesRepository
{
    Task<List<AssetMovementsSummaryOutput>> GetAssetMovementSummariesAsync(
        AccountId accountId, int year, IReadOnlyList<AssetMovementQueryItem> assets, CancellationToken cancellationToken);

    Task<List<FinancialMovement>> GetGoalMovementsAsync(
        AccountId accountId, Guid goalId, CancellationToken cancellationToken);

    Task<Guid?> GetFirstActivePaymentMethodIdAsync(AccountId accountId, CancellationToken cancellationToken);

    Task ClearAssetReferencesAsync(AccountId accountId, Guid assetId, CancellationToken cancellationToken);

    Task ClearGoalReferencesAsync(AccountId accountId, Guid goalId, CancellationToken cancellationToken);
}
