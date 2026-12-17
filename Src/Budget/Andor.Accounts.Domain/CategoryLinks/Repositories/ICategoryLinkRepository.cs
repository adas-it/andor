using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.CategoryLinks.Repositories;

public interface ICategoryLinkRepository
{
    Task<IReadOnlyList<CategoryLink>> GetByAccountAsync(AccountId accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<CategoryLink>> GetBySubCategoryAsync(AccountId accountId, SubCategoryId subCategoryId, CancellationToken cancellationToken);

    Task ReplaceAsync(AccountId accountId, IReadOnlyList<CategoryLink> links, CancellationToken cancellationToken);

    Task RemoveByAssetIdAsync(AccountId accountId, Guid assetId, CancellationToken cancellationToken);

    Task RemoveByGoalIdAsync(AccountId accountId, Guid goalId, CancellationToken cancellationToken);
}
