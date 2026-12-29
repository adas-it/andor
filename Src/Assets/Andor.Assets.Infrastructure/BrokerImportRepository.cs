using Andor.Assets.Application.Import;
using Andor.Assets.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Assets.Infrastructure;

public sealed class BrokerImportRepository(AssetsContext context) : IBrokerImportRepository
{
    public Task<BrokerImport?> GetImportAsync(Guid accountId, Guid brokerId, Guid importId, CancellationToken cancellationToken)
        => context.BrokerImports
            .FirstOrDefaultAsync(x => x.AccountId == accountId && x.BrokerId == brokerId && x.Id == importId, cancellationToken);

    public Task<List<BrokerImport>> ListImportsAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
        => context.BrokerImports.AsNoTracking()
            .Where(x => x.AccountId == accountId && x.BrokerId == brokerId)
            .ToListAsync(cancellationToken);

    public Task<List<BrokerActivity>> ListActivitiesAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
        => context.BrokerActivities.AsNoTracking()
            .Where(x => x.AccountId == accountId && x.BrokerId == brokerId)
            .ToListAsync(cancellationToken);

    public Task<List<BrokerActivity>> ListActivitiesToEditAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
        => context.BrokerActivities
            .Where(x => x.AccountId == accountId && x.BrokerId == brokerId)
            .ToListAsync(cancellationToken);

    public Task<BrokerActivity?> GetActivityAsync(Guid accountId, Guid brokerId, Guid activityId, CancellationToken cancellationToken)
        => context.BrokerActivities
            .FirstOrDefaultAsync(x => x.AccountId == accountId && x.BrokerId == brokerId && x.Id == activityId, cancellationToken);

    public async Task AddAsync(BrokerImport import, IReadOnlyList<Holding> newHoldings, IReadOnlyList<HoldingTrade> trades,
        IReadOnlyList<BrokerActivity> activities, CancellationToken cancellationToken)
    {
        _ = await context.BrokerImports.AddAsync(import, cancellationToken);
        await context.Holdings.AddRangeAsync(newHoldings, cancellationToken);
        await context.HoldingTrades.AddRangeAsync(trades, cancellationToken);
        await context.BrokerActivities.AddRangeAsync(activities, cancellationToken);
    }

    public Task RemoveActivityAsync(BrokerActivity activity, CancellationToken cancellationToken)
    {
        _ = context.BrokerActivities.Remove(activity);
        return Task.CompletedTask;
    }

    public async Task RemoveImportAsync(BrokerImport import, CancellationToken cancellationToken)
    {
        var holdings = await context.Holdings
            .Include(h => h.Trades)
            .Where(h => h.AccountId == import.AccountId && h.Trades.Any(t => t.ImportId == import.Id))
            .ToListAsync(cancellationToken);
        foreach (var holding in holdings)
        {
            if (holding.Trades.All(t => t.ImportId == import.Id))
            {
                _ = context.Holdings.Remove(holding);
            }
            else
            {
                context.HoldingTrades.RemoveRange(holding.Trades.Where(t => t.ImportId == import.Id).ToList());
            }
        }

        context.BrokerActivities.RemoveRange(await context.BrokerActivities
            .Where(a => a.AccountId == import.AccountId && a.ImportId == import.Id)
            .ToListAsync(cancellationToken));
        _ = context.BrokerImports.Remove(import);
    }

    public async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }
}
