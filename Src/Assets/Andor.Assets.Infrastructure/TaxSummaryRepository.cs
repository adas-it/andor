using Andor.Assets.Application;
using Andor.Assets.Application.Tax;
using Andor.Assets.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Assets.Infrastructure;

public sealed class TaxSummaryRepository(AssetsContext context) : ITaxSummaryRepository
{
    public Task<List<Holding>> ListHoldingsAsync(Guid accountId, bool toEdit, CancellationToken cancellationToken)
    {
        var holdings = context.Holdings.Where(h => h.AccountId == accountId);
        return (toEdit ? holdings : holdings.AsNoTracking().Include(h => h.Trades)).ToListAsync(cancellationToken);
    }

    public Task<List<BrokerActivity>> ListIncomeAsync(Guid accountId, CancellationToken cancellationToken)
        => context.BrokerActivities.AsNoTracking()
            .Where(a => a.AccountId == accountId && (a.Kind == BrokerActivityKind.Dividend || a.Kind == BrokerActivityKind.Interest))
            .ToListAsync(cancellationToken);

    public Task<BrokerActivity?> GetActivityAsync(Guid accountId, Guid activityId, CancellationToken cancellationToken)
        => context.BrokerActivities.FirstOrDefaultAsync(a => a.AccountId == accountId && a.Id == activityId, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}

public sealed class SecurityRepository(AssetsContext context) : ISecurityRepository
{
    private const int MaxMatches = 20;

    public Task<List<Security>> ListByTickerAsync(string ticker, CancellationToken cancellationToken)
        => context.Securities.AsNoTracking()
            .Where(s => s.Ticker == ticker)
            .OrderBy(s => s.Isin)
            .Take(MaxMatches)
            .ToListAsync(cancellationToken);

    public async Task AddMissingAsync(IReadOnlyList<Security> securities, CancellationToken cancellationToken)
    {
        var isins = securities.Select(s => s.Isin).ToList();
        var known = await context.Securities.Where(s => isins.Contains(s.Isin)).Select(s => s.Isin).ToListAsync(cancellationToken);
        var added = securities.Where(s => !known.Contains(s.Isin)).ToList();
        if (added.Count == 0)
        {
            return;
        }

        context.Securities.AddRange(added);
        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // another import added one of them at the same time; the next one adds the rest
            foreach (var security in added)
            {
                context.Entry(security).State = EntityState.Detached;
            }
        }
    }
}
