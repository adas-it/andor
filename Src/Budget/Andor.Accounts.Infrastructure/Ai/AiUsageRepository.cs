using Andor.Accounts.Application.Ai;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Ai;

public class AiUsageConfig : IEntityTypeConfiguration<AiUsage>
{
    public void Configure(EntityTypeBuilder<AiUsage> entity)
    {
        _ = entity.ToTable(nameof(AiUsage), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Model).HasMaxLength(100).IsRequired();
        _ = entity.Property(x => x.Kind).HasMaxLength(30).IsRequired().HasDefaultValue(AiUsageKinds.DocumentRead);
        _ = entity.Property(x => x.Version).IsConcurrencyToken();
        _ = entity.HasIndex(x => new { x.AccountId, x.Month, x.Model, x.UserId, x.Kind }).IsUnique();
        _ = entity.HasIndex(x => new { x.BillingOwnerId, x.Month });
    }
}

public sealed class AiUsageRepository(AccountsContext context) : IAiUsageRepository
{
    public async Task<(long Credits, int Imports)> UsedAsync(Guid billingOwnerId, DateOnly month, IReadOnlyList<string> importKinds,
        CancellationToken cancellationToken)
    {
        var rows = await context.Set<AiUsage>().AsNoTracking()
            .Where(x => x.BillingOwnerId == billingOwnerId && x.Month == month)
            .GroupBy(x => x.Kind)
            .Select(g => new { g.Key, Credits = g.Sum(x => x.Credits), Count = g.Sum(x => x.Count) })
            .ToListAsync(cancellationToken);
        return (rows.Sum(x => x.Credits), rows.Where(x => importKinds.Contains(x.Key)).Sum(x => x.Count));
    }

    /// <summary>
    /// One row per model. The use and its credits go on the row of its last call (the one that answered); the others keep
    /// only their tokens.
    /// </summary>
    public async Task<bool> TryAddAsync(AiUse use, DateOnly month, IReadOnlyList<AiCall> calls, long credits, bool counts,
        CancellationToken cancellationToken)
    {
        var models = calls.Select(c => c.Model).Distinct().ToList();
        var rows = await context.Set<AiUsage>()
            .Where(x => x.AccountId == use.AccountId && x.Month == month && x.UserId == use.UserId && x.Kind == use.Kind && models.Contains(x.Model))
            .ToListAsync(cancellationToken);
        for (var i = 0; i < calls.Count; i++)
        {
            var row = rows.FirstOrDefault(x => x.Model == calls[i].Model);
            if (row is null)
            {
                row = AiUsage.New(use.AccountId, use.BillingOwnerId, month, calls[i].Model, use.UserId, use.Kind);
                rows.Add(row);
                _ = context.Set<AiUsage>().Add(row);
            }

            var answered = i == calls.Count - 1;
            row.Add(calls[i].Tokens, answered ? credits : 0, answered && counts);
        }

        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // another use changed the row, or created it, at the same time
            return false;
        }
    }
}
