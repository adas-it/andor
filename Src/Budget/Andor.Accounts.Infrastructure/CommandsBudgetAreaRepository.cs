using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.BudgetAreas.Repositories;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class CommandsBudgetAreaRepository(AccountsContext context) : ICommandsBudgetAreaRepository
{
    private readonly DbSet<BudgetArea> _areas = context.Set<BudgetArea>();

    public async Task<BudgetAreaPlan?> GetAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var areas = await _areas
            .AsNoTracking()
            .Include(x => x.SubCategories)
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

        // Without its default area the rows are not a usable plan: the account goes on with the defaults.
        return areas.Count(x => x.IsDefault) == 1 ? BudgetAreaPlan.Load(accountId, areas) : null;
    }

    public async Task ReplaceAsync(AccountId accountId, BudgetAreaPlan? plan, CancellationToken cancellationToken)
    {
        // Links first, then areas; the new rows are added in the same save (one transaction).
        var links = await context.Set<BudgetAreaSubCategory>().Where(x => x.AccountId == accountId).ToListAsync(cancellationToken);
        context.Set<BudgetAreaSubCategory>().RemoveRange(links);
        var stale = await _areas.Where(x => x.AccountId == accountId).ToListAsync(cancellationToken);
        _areas.RemoveRange(stale);

        if (plan is not null)
        {
            foreach (var area in plan.Areas)
            {
                var tracked = stale.FirstOrDefault(x => x.Id == area.Id);
                if (tracked is not null)
                {
                    // Same id kept: update the row instead of a delete + insert of the same key.
                    context.Entry(tracked).State = EntityState.Detached;
                    context.Entry(area).State = EntityState.Modified;
                }
                else
                {
                    context.Entry(area).State = EntityState.Added;
                }

                foreach (var link in area.SubCategories)
                {
                    var old = links.FirstOrDefault(x => x.BudgetAreaId == link.BudgetAreaId && x.SubCategoryId == link.SubCategoryId);
                    if (old is not null)
                    {
                        context.Entry(old).State = EntityState.Detached;
                        context.Entry(link).State = EntityState.Unchanged;
                    }
                    else
                    {
                        context.Entry(link).State = EntityState.Added;
                    }
                }
            }
        }

        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }
}
