using Andor.Assets.Domain;

namespace Andor.Assets.Application;

public interface IAssetRepository
{
    Task<List<Asset>> ListByAccountAsync(Guid accountId, bool includeArchived, CancellationToken cancellationToken);
    Task<Asset?> GetByIdAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<List<Asset>> GetByIdsAsync(Guid accountId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
    Task<int> CountActiveAsync(Guid accountId, CancellationToken cancellationToken);
    Task AddAsync(Asset asset, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
    Task DeleteAsync(Asset asset, CancellationToken cancellationToken);
}

public sealed record PlanningAccess(
    bool IsMember,
    bool CanView,
    bool CanEdit,
    Guid BillingOwnerId,
    string Currency,
    int? AssetsMax);

public sealed record AssetMovementSummary(Guid AssetId, decimal SumSinceValueDate, decimal YearTotal, int MovementCount);

public interface IAccountsGateway
{
    Task<PlanningAccess> GetAccessAsync(Guid accountId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<Guid, AssetMovementSummary>> GetAssetMovementsAsync(
        Guid accountId, int year, IReadOnlyList<(Guid AssetId, DateOnly ValueDate)> assets, CancellationToken cancellationToken);
}
