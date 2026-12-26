using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure.Entitlements;

public sealed class UsageQueries(AccountsContext context) : IUsageQueries
{
    public async Task<IReadOnlyList<(string Kind, int Count, long Credits)>> AiByKindAsync(Guid billingOwnerId, DateOnly month,
        CancellationToken cancellationToken)
        => (await context.Set<AiUsage>().AsNoTracking()
                .Where(x => x.BillingOwnerId == billingOwnerId && x.Month == month)
                .GroupBy(x => x.Kind)
                .Select(g => new { g.Key, Count = g.Sum(x => x.Count), Credits = g.Sum(x => x.Credits) })
                .ToListAsync(cancellationToken))
            .Select(x => (x.Key, x.Count, x.Credits))
            .ToList();

    public async Task<IReadOnlyList<(Guid? UserId, int Count, long Credits)>> AiByUserAsync(Guid accountId, DateOnly month, CancellationToken cancellationToken)
        => (await context.Set<AiUsage>().AsNoTracking()
                .Where(x => x.AccountId == accountId && x.Month == month)
                .GroupBy(x => x.UserId)
                .Select(g => new { g.Key, Count = g.Sum(x => x.Count), Credits = g.Sum(x => x.Credits) })
                .ToListAsync(cancellationToken))
            .Select(x => (x.Key, x.Count, x.Credits))
            .ToList();

    public async Task<long> StorageBytesAsync(Guid billingOwnerId, CancellationToken cancellationToken)
    {
        var accounts = await context.Set<Account>().AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.BillingOwnerUserId == billingOwnerId)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
        var ids = accounts.Select(a => a.Value).ToList();
        return await context.Set<FinancialMovementAttachment>().AsNoTracking()
            .Where(x => ids.Contains(x.AccountId))
            .SumAsync(x => (long?)x.SizeBytes, cancellationToken) ?? 0;
    }

    public async Task<IReadOnlyList<(int Kind, long Bytes)>> StorageByKindAsync(Guid accountId, CancellationToken cancellationToken)
        => (await context.Set<FinancialMovementAttachment>().AsNoTracking()
                .Where(x => x.AccountId == accountId)
                .GroupBy(x => x.Kind)
                .Select(g => new { g.Key, Bytes = g.Sum(x => x.SizeBytes) })
                .ToListAsync(cancellationToken))
            .Select(x => ((int)x.Key, x.Bytes))
            .ToList();

    public async Task<DateTime?> OldestMovementAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        return await context.Set<FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == id && !x.IsDeleted)
            .MinAsync(x => (DateTime?)x.Date, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> AccountNamesAsync(Guid billingOwnerId, CancellationToken cancellationToken)
        => (await context.Set<Account>().AsNoTracking()
                .Where(a => a.BillingOwnerUserId == billingOwnerId && !a.IsDeleted)
                .ToListAsync(cancellationToken))
            .Select(a => a.Name.Value ?? string.Empty)
            .OrderBy(n => n)
            .ToList();

    public async Task<IReadOnlyList<Guid>> MemberIdsAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        return await context.Set<AccountUser>().AsNoTracking().Where(x => x.AccountId == id).Select(x => x.UserId).ToListAsync(cancellationToken);
    }

    public async Task<(bool IsDefault, string? Name)> PlanAsync(string planCode, CancellationToken cancellationToken)
    {
        var plan = await context.Set<PlanEntitlementsSnapshot>().AsNoTracking().FirstOrDefaultAsync(x => x.PlanCode == planCode, cancellationToken);
        return plan is null ? (true, null) : (plan.IsDefault, plan.Name);
    }

    public Task<BillingOwnerSubscription?> SubscriptionAsync(Guid billingOwnerId, CancellationToken cancellationToken)
        => context.Set<BillingOwnerSubscription>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == billingOwnerId, cancellationToken);

    public async Task<IReadOnlyList<LargestAttachmentOutput>> LargestAttachmentsAsync(Guid accountId, int take, CancellationToken cancellationToken)
    {
        var files = await context.Set<FinancialMovementAttachment>().AsNoTracking()
            .Where(x => x.AccountId == accountId)
            .OrderByDescending(x => x.SizeBytes)
            .Take(take)
            .ToListAsync(cancellationToken);
        var ids = files.Select(f => FinancialMovementId.Load(f.FinancialMovementId)).Distinct().ToList();
        var movements = await context.Set<FinancialMovement>().AsNoTracking().IgnoreQueryFilters()
            .Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, m.Name, m.Date })
            .ToListAsync(cancellationToken);
        return files
            .Select(f =>
            {
                var movement = movements.FirstOrDefault(m => m.Id.Value == f.FinancialMovementId);
                return new LargestAttachmentOutput(f.Id.ToString(), f.FileName, FinancialMovementAttachment.KindCode(f.Kind), f.SizeBytes, f.UploadedAt,
                    f.FinancialMovementId.ToString(), movement?.Name ?? string.Empty, movement?.Date ?? f.UploadedAt);
            })
            .ToList();
    }
}
