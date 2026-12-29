using Andor.Assets.Application;
using Andor.Assets.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Assets.Infrastructure;

public sealed class BrokerRepository(AssetsContext context) : IBrokerRepository
{
    public Task<List<Asset>> ListBrokersAsync(Guid accountId, CancellationToken cancellationToken)
        => context.Assets
            .Where(a => a.AccountId == accountId && a.Type == AssetType.Investment && !a.Archived)
            .OrderByDescending(a => a.IsFavorite)
            .ThenBy(a => a.Priority)
            .ThenByDescending(a => a.CurrentValue)
            .ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);

    public Task<List<Asset>> ListAllBrokersAsync(Guid accountId, CancellationToken cancellationToken)
        => context.Assets.AsNoTracking()
            .Where(a => a.AccountId == accountId && a.Type == AssetType.Investment)
            .OrderBy(a => a.Name)
            .ToListAsync(cancellationToken);

    public Task<Asset?> GetBrokerAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
        => context.Assets
            .Include(a => a.Valuations)
            .FirstOrDefaultAsync(a => a.AccountId == accountId && a.Id == brokerId && a.Type == AssetType.Investment, cancellationToken);

    public Task<List<BrokerEntry>> ListEntriesAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
        => context.BrokerEntries
            .Where(e => e.AccountId == accountId && e.BrokerId == brokerId)
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<List<BrokerEntry>> ListEntriesForBrokersAsync(Guid accountId, IReadOnlyCollection<Guid> brokerIds, CancellationToken cancellationToken)
        => brokerIds.Count == 0
            ? Task.FromResult(new List<BrokerEntry>())
            : context.BrokerEntries
                .AsNoTracking()
                .Where(e => e.AccountId == accountId && brokerIds.Contains(e.BrokerId))
                .ToListAsync(cancellationToken);

    public Task<BrokerEntry?> GetEntryAsync(Guid accountId, Guid brokerId, Guid entryId, CancellationToken cancellationToken)
        => context.BrokerEntries
            .FirstOrDefaultAsync(e => e.AccountId == accountId && e.BrokerId == brokerId && e.Id == entryId, cancellationToken);

    public Task AddEntryAsync(BrokerEntry entry, CancellationToken cancellationToken)
        => context.BrokerEntries.AddAsync(entry, cancellationToken).AsTask();

    public Task DeleteEntryAsync(BrokerEntry entry, CancellationToken cancellationToken)
    {
        context.BrokerEntries.Remove(entry);
        return Task.CompletedTask;
    }

    public Task<List<BrokerPart>> ListPartsAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
        => context.BrokerParts
            .Include(p => p.Targets)
            .Where(p => p.AccountId == accountId && p.BrokerId == brokerId)
            .OrderBy(p => p.Order)
            .ThenBy(p => p.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<List<BrokerPart>> ListPartsForBrokersAsync(Guid accountId, IReadOnlyCollection<Guid> brokerIds, CancellationToken cancellationToken)
        => brokerIds.Count == 0
            ? Task.FromResult(new List<BrokerPart>())
            : context.BrokerParts
                .AsNoTracking()
                .Include(p => p.Targets)
                .Where(p => p.AccountId == accountId && brokerIds.Contains(p.BrokerId))
                .OrderBy(p => p.Order)
                .ThenBy(p => p.CreatedAt)
                .ToListAsync(cancellationToken);

    public Task<List<BrokerPart>> ListPartsBySubjectAsync(
        Guid accountId, BrokerPartSubjectType? subjectType, Guid? subjectId, CancellationToken cancellationToken)
    {
        var query = context.BrokerParts
            .AsNoTracking()
            .Where(p => p.AccountId == accountId && p.Kind == BrokerPartKind.Subject && p.SubjectType != null && p.SubjectId != null);

        if (subjectType.HasValue)
        {
            query = query.Where(p => p.SubjectType == subjectType.Value);
        }

        if (subjectId.HasValue && subjectId.Value != Guid.Empty)
        {
            query = query.Where(p => p.SubjectId == subjectId.Value);
        }

        return query.OrderBy(p => p.Order).ThenBy(p => p.Name).ToListAsync(cancellationToken);
    }

    public Task<BrokerPart?> GetPartAsync(Guid accountId, Guid brokerId, Guid partId, CancellationToken cancellationToken)
        => context.BrokerParts
            .Include(p => p.Targets)
            .FirstOrDefaultAsync(p => p.AccountId == accountId && p.BrokerId == brokerId && p.Id == partId, cancellationToken);

    public Task AddPartAsync(BrokerPart part, CancellationToken cancellationToken)
        => context.BrokerParts.AddAsync(part, cancellationToken).AsTask();

    public Task DeletePartAsync(BrokerPart part, CancellationToken cancellationToken)
    {
        context.BrokerParts.Remove(part);
        return Task.CompletedTask;
    }

    public async Task ReplacePartTargetsAsync(Guid partId, IReadOnlyList<BrokerPartTarget> targets, CancellationToken cancellationToken)
    {
        var existing = await context.BrokerPartTargets
            .Where(t => t.PartId == partId)
            .ToListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            context.BrokerPartTargets.RemoveRange(existing);
        }

        if (targets.Count > 0)
        {
            await context.BrokerPartTargets.AddRangeAsync(targets, cancellationToken);
        }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
        => context.SaveChangesAsync(cancellationToken);
}
