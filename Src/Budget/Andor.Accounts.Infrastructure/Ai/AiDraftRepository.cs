using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure.Ai;

public class AiDraftConfig : IEntityTypeConfiguration<AiDraft>
{
    public void Configure(EntityTypeBuilder<AiDraft> entity)
    {
        _ = entity.ToTable(nameof(AiDraft), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.FileHash).HasMaxLength(64).IsRequired();
        _ = entity.Property(x => x.FileName).HasMaxLength(200).IsRequired();
        _ = entity.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        _ = entity.Property(x => x.BlobName).HasMaxLength(400).IsRequired();
        _ = entity.Property(x => x.DocumentType).HasMaxLength(20).IsRequired();
        _ = entity.Property(x => x.DraftJson).IsRequired();
        _ = entity.Property(x => x.WarningsJson).IsRequired();
        _ = entity.HasIndex(x => new { x.AccountId, x.FileHash });
        _ = entity.HasIndex(x => x.ExpiresAt);
    }
}

public class AiUsageConfig : IEntityTypeConfiguration<AiUsage>
{
    public void Configure(EntityTypeBuilder<AiUsage> entity)
    {
        _ = entity.ToTable(nameof(AiUsage), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Model).HasMaxLength(100).IsRequired();
        _ = entity.Property(x => x.Kind).HasMaxLength(30).IsRequired().HasDefaultValue(AiUsageKinds.DocumentRead);
        _ = entity.HasIndex(x => new { x.AccountId, x.Month, x.Model, x.UserId, x.Kind }).IsUnique();
        _ = entity.HasIndex(x => new { x.BillingOwnerId, x.Month });
    }
}

public class AiDraftRepository(AccountsContext context) : IAiDraftRepository
{
    public Task<AiDraft?> GetAsync(Guid accountId, Guid draftId, CancellationToken cancellationToken)
        => context.Set<AiDraft>().FirstOrDefaultAsync(x => x.Id == draftId && x.AccountId == accountId, cancellationToken);

    public Task<AiDraft?> FindByHashAsync(Guid accountId, string fileHash, DateTime utcNow, CancellationToken cancellationToken)
        => context.Set<AiDraft>().AsNoTracking()
            .Where(x => x.AccountId == accountId && x.FileHash == fileHash && x.ExpiresAt > utcNow)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<AiDraft>> ExpiredAsync(DateTime utcNow, int take, CancellationToken cancellationToken)
        => await context.Set<AiDraft>().Where(x => x.ExpiresAt <= utcNow).OrderBy(x => x.ExpiresAt).Take(take)
            .ToListAsync(cancellationToken);

    public void Add(AiDraft draft) => context.Set<AiDraft>().Add(draft);

    public void Remove(AiDraft draft) => context.Set<AiDraft>().Remove(draft);

    public async Task<int> UsedAsync(Guid billingOwnerId, DateOnly month, CancellationToken cancellationToken)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        return await context.Set<AiUsage>().Where(x => x.BillingOwnerId == billingOwnerId && x.Month == first)
            .SumAsync(x => (int?)x.Count, cancellationToken) ?? 0;
    }

    public async Task RecordUsageAsync(Guid accountId, Guid billingOwnerId, DateOnly month, string model, long inputTokens,
        long outputTokens, Guid? userId, string kind, CancellationToken cancellationToken)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        bool Same(AiUsage x) => x.AccountId == accountId && x.Month == first && x.Model == model && x.UserId == userId && x.Kind == kind;
        var usage = context.Set<AiUsage>().Local.FirstOrDefault(Same)
                    ?? await context.Set<AiUsage>()
                        .FirstOrDefaultAsync(x => x.AccountId == accountId && x.Month == first && x.Model == model && x.UserId == userId &&
                                                  x.Kind == kind, cancellationToken);
        if (usage is null)
        {
            usage = AiUsage.New(accountId, billingOwnerId, first, model, userId, kind);
            _ = context.Set<AiUsage>().Add(usage);
        }

        usage.Add(inputTokens, outputTokens);
    }

    public async Task<IReadOnlyList<KnownMerchant>> KnownMerchantsAsync(Guid accountId, DateTime since, int take,
        CancellationToken cancellationToken)
    {
        var rows = await context.Set<FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == Andor.Accounts.Domain.Accounts.ValueObjects.AccountId.Load(accountId) && x.Date >= since && x.Name != "")
            .OrderByDescending(x => x.Date)
            .Take(2000)
            .Select(x => new { x.Name, x.SubCategoryId, x.PaymentMethodId })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => Andor.Accounts.Application.Import.MovementNames.Normalize(x.Name))
            .OrderByDescending(g => g.Count())
            .Take(take)
            .Select(g => new KnownMerchant(
                g.First().Name.Trim(),
                g.Where(x => x.SubCategoryId is not null).GroupBy(x => x.SubCategoryId!.Value.Value)
                    .OrderByDescending(s => s.Count()).Select(s => (Guid?)s.Key).FirstOrDefault(),
                g.GroupBy(x => x.PaymentMethodId.Value).OrderByDescending(p => p.Count()).Select(p => (Guid?)p.Key).FirstOrDefault(),
                g.Count()))
            .ToList();
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken) => _ = await context.SaveChangesAsync(cancellationToken);
}

/// <summary>Hourly: removes the drafts older than 24 h and their temporary files.</summary>
public sealed class AiDraftCleanupJob(IServiceScopeFactory scopes, IAttachmentStorage storage, ILogger<AiDraftCleanupJob> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _ = await CleanAsync(DateTime.UtcNow, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "AI draft cleanup failed; retrying on the next run");
                }

                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the stopping token was cancelled.
        }
    }

    public async Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            using var scope = scopes.CreateScope();
            var drafts = scope.ServiceProvider.GetRequiredService<IAiDraftRepository>();
            var expired = await drafts.ExpiredAsync(utcNow, 200, cancellationToken);
            if (expired.Count == 0)
            {
                return total;
            }

            foreach (var draft in expired)
            {
                drafts.Remove(draft);
            }

            await drafts.SaveChangesAsync(cancellationToken);
            foreach (var draft in expired)
            {
                await storage.DeleteAsync(draft.BlobName, cancellationToken);
            }

            total += expired.Count;
            if (expired.Count < 200)
            {
                return total;
            }
        }
    }
}
