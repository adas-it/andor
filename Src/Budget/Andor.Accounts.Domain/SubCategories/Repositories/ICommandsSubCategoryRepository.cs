using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.SeedWork.CommandRepository;

namespace Andor.Accounts.Domain.SubCategories.Repositories;

public interface ICommandsSubCategoryRepository : ICommandRepository<SubCategory, SubCategoryId>
{
    Task<IReadOnlyList<SubCategory>> GetTemplatesAsync(CancellationToken cancellationToken);

    /// <summary>The given subcategories, deleted ones included (e.g. to label old budget lines).</summary>
    Task<IReadOnlyList<SubCategory>> GetManyIncludingDeletedAsync(IReadOnlyCollection<SubCategoryId> ids, CancellationToken cancellationToken);
}
