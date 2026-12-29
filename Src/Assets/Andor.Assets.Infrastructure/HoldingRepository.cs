using Andor.Assets.Application;
using Andor.Assets.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Assets.Infrastructure;

public sealed class HoldingRepository(AssetsContext context) : IHoldingRepository
{
    public Task<List<Holding>> ListByBrokerAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
        => context.Holdings
            .Include(h => h.Trades)
            .Where(h => h.AccountId == accountId && h.BrokerId == brokerId)
            .OrderBy(h => h.Ticker)
            .ToListAsync(cancellationToken);

    public Task<Holding?> GetByIdAsync(Guid accountId, Guid brokerId, Guid holdingId, CancellationToken cancellationToken)
        => context.Holdings
            .Include(h => h.Trades)
            .FirstOrDefaultAsync(h => h.AccountId == accountId && h.BrokerId == brokerId && h.Id == holdingId, cancellationToken);

    public Task AddAsync(Holding holding, CancellationToken cancellationToken)
        => context.Holdings.AddAsync(holding, cancellationToken).AsTask();

    public Task DeleteAsync(Holding holding, CancellationToken cancellationToken)
    {
        context.Holdings.Remove(holding);
        return Task.CompletedTask;
    }

    public Task AddTradeAsync(HoldingTrade trade, CancellationToken cancellationToken)
        => context.HoldingTrades.AddAsync(trade, cancellationToken).AsTask();

    public Task<HoldingTrade?> GetTradeAsync(Guid accountId, Guid holdingId, Guid tradeId, CancellationToken cancellationToken)
        => context.HoldingTrades
            .FirstOrDefaultAsync(t => t.AccountId == accountId && t.HoldingId == holdingId && t.Id == tradeId, cancellationToken);

    public Task DeleteTradeAsync(HoldingTrade trade, CancellationToken cancellationToken)
    {
        context.HoldingTrades.Remove(trade);
        return Task.CompletedTask;
    }

    public async Task DetachPartAsync(Guid accountId, Guid partId, DateTime utcNow, CancellationToken cancellationToken)
    {
        var holdings = await context.Holdings
            .Where(h => h.AccountId == accountId && h.PartId == partId)
            .ToListAsync(cancellationToken);
        foreach (var h in holdings)
        {
            h.DetachPart(utcNow);
        }
    }

    public async Task MoveBrokerHoldingsAsync(
        Guid accountId, Guid sourceBrokerId, Guid targetBrokerId, Guid? targetPartId, DateTime utcNow, CancellationToken cancellationToken)
    {
        var holdings = await context.Holdings
            .Where(h => h.AccountId == accountId && h.BrokerId == sourceBrokerId)
            .ToListAsync(cancellationToken);
        foreach (var h in holdings)
        {
            h.MoveToBroker(targetBrokerId, targetPartId, utcNow);
        }

        // the imported history follows; a row that both brokers have stays once
        var kept = (await context.BrokerActivities
            .Where(a => a.AccountId == accountId && a.BrokerId == targetBrokerId)
            .ToListAsync(cancellationToken)).ToDictionary(a => a.ImportKey, StringComparer.Ordinal);
        foreach (var activity in await context.BrokerActivities
                     .Where(a => a.AccountId == accountId && a.BrokerId == sourceBrokerId)
                     .ToListAsync(cancellationToken))
        {
            if (kept.TryGetValue(activity.ImportKey, out var same))
            {
                _ = same.FillTax(activity.GrossAmount, activity.ForeignTax, activity.TaxNote, activity.Isin);
                _ = context.BrokerActivities.Remove(activity);
            }
            else
            {
                activity.MoveToBroker(targetBrokerId);
            }
        }

        foreach (var import in await context.BrokerImports
                     .Where(i => i.AccountId == accountId && i.BrokerId == sourceBrokerId)
                     .ToListAsync(cancellationToken))
        {
            import.MoveToBroker(targetBrokerId);
        }
    }

    public Task<List<ExchangeRate>> ListExchangeRatesAsync(Guid accountId, CancellationToken cancellationToken)
        => context.ExchangeRates
            .Where(r => r.AccountId == accountId)
            .OrderBy(r => r.Currency)
            .ToListAsync(cancellationToken);

    public Task<ExchangeRate?> GetExchangeRateAsync(Guid accountId, string currency, CancellationToken cancellationToken)
    {
        var normalized = currency.Trim().ToUpperInvariant();
        return context.ExchangeRates
            .FirstOrDefaultAsync(r => r.AccountId == accountId && r.Currency == normalized, cancellationToken);
    }

    public Task AddExchangeRateAsync(ExchangeRate rate, CancellationToken cancellationToken)
        => context.ExchangeRates.AddAsync(rate, cancellationToken).AsTask();

    public Task SaveChangesAsync(CancellationToken cancellationToken)
        => context.SaveChangesAsync(cancellationToken);
}
