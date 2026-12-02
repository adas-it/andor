using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class CommandsAnnualBudgetRepository(AccountsContext context) : ICommandsAnnualBudgetRepository
{
    private readonly DbSet<AnnualBudget> _budgets = context.Set<AnnualBudget>();

    public Task<AnnualBudget?> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken)
        => _budgets
            .AsNoTracking()
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.AccountId == accountId && x.Year == year, cancellationToken);

    public async Task<bool> PersistAsync(AnnualBudget entity, CancellationToken cancellationToken)
    {
        // The aggregate lives in an actor and arrives detached. Replace() always builds new line rows (new ids), so:
        // root Added or Modified (Version is the concurrency token, checked against the version it was loaded with),
        // old line rows Deleted, new ones Added.
        var isNew = !await _budgets.AsNoTracking().AnyAsync(x => x.Id == entity.Id, cancellationToken);

        if (isNew)
        {
            _ = _budgets.Add(entity);
        }
        else
        {
            var root = context.Entry(entity);
            root.State = EntityState.Modified;
            root.Property(x => x.Version).OriginalValue = entity.Version - 1;

            var kept = entity.Lines.Select(x => x.Id).ToHashSet();
            var stale = await context.Set<AnnualBudgetLine>()
                .Where(x => x.AnnualBudgetId == entity.Id)
                .ToListAsync(cancellationToken);
            context.Set<AnnualBudgetLine>().RemoveRange(stale.Where(x => !kept.Contains(x.Id)));

            foreach (var line in entity.Lines.Where(x => stale.All(s => s.Id != x.Id)))
            {
                context.Entry(line).State = EntityState.Added;
            }
        }

        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException) when (isNew)
        {
            // Unique (AccountId, Year): the first save of this year happened elsewhere.
            return false;
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }
}
