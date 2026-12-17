using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CategoryLinks;
using Andor.Accounts.Domain.CategoryLinks.Repositories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public sealed class CategoryLinkRepository(AccountsContext context) : ICategoryLinkRepository
{
    public async Task<IReadOnlyList<CategoryLink>> GetByAccountAsync(AccountId accountId, CancellationToken cancellationToken)
        => await context.CategoryLinks
            .AsNoTracking()
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CategoryLink>> GetBySubCategoryAsync(AccountId accountId, SubCategoryId subCategoryId, CancellationToken cancellationToken)
        => await context.CategoryLinks
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && x.SubCategoryId == subCategoryId)
            .ToListAsync(cancellationToken);

    public async Task ReplaceAsync(AccountId accountId, IReadOnlyList<CategoryLink> links, CancellationToken cancellationToken)
    {
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var existing = await context.CategoryLinks
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

        if (existing.Count > 0)
        {
            context.CategoryLinks.RemoveRange(existing);
            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
        }

        if (links.Count > 0)
        {
            await context.CategoryLinks.AddRangeAsync(links, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task RemoveByAssetIdAsync(AccountId accountId, Guid assetId, CancellationToken cancellationToken)
    {
        var matches = await context.CategoryLinks
            .Where(x => x.AccountId == accountId && x.AssetId == assetId)
            .ToListAsync(cancellationToken);
        if (matches.Count == 0)
        {
            return;
        }

        context.CategoryLinks.RemoveRange(matches);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveByGoalIdAsync(AccountId accountId, Guid goalId, CancellationToken cancellationToken)
    {
        var matches = await context.CategoryLinks
            .Where(x => x.AccountId == accountId && x.GoalId == goalId)
            .ToListAsync(cancellationToken);
        if (matches.Count == 0)
        {
            return;
        }

        context.CategoryLinks.RemoveRange(matches);
        await context.SaveChangesAsync(cancellationToken);
    }
}
