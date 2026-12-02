using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.Repositories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class CommandsSubCategoryRepository(AccountsContext context) : ICommandsSubCategoryRepository
{
    protected readonly DbSet<SubCategory> DbSet = context.Set<SubCategory>();

    public Task<SubCategory?> GetByIdAsync(SubCategoryId id, CancellationToken cancellationToken)
    {
        var entity = DbSet
            .Include(x => x.Category)
            .Include(x => x.DefaultPaymentMethod)
            .FirstOrDefault(x => x.Id == id);

        return Task.FromResult(entity);
    }

    public Task<IReadOnlyList<SubCategory>> GetTemplatesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<SubCategory> entities = DbSet
            .Include(x => x.Category)
            .Include(x => x.DefaultPaymentMethod)
            .Where(x => x.Owner == null)
            .ToList();

        return Task.FromResult(entities);
    }

    public async Task<IReadOnlyList<SubCategory>> GetManyIncludingDeletedAsync(IReadOnlyCollection<SubCategoryId> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await DbSet
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(x => x.Category)
            .Where(x => ids.Contains(x.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task PersistAsync(SubCategory entity, CancellationToken cancellationToken)
    {
        context.Upsert<SubCategory, SubCategoryId>(entity);

        _ = await context.SaveChangesAsync(cancellationToken);
    }
}
