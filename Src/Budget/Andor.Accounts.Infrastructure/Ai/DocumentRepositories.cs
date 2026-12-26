using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Infrastructure.Context;
using Andor.Foundation.Infrastructure.Encryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure.Ai;

public sealed class DocumentReadingConfig : IEntityTypeConfiguration<DocumentReading>
{
    public void Configure(EntityTypeBuilder<DocumentReading> entity)
    {
        _ = entity.ToTable(nameof(DocumentReading), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.FileHash).HasMaxLength(64).IsRequired();
        _ = entity.Property(x => x.FileName)
            .HasConversion(FieldEncryption.Converter("Accounts.DocumentReading.FileName"))
            .HasMaxLength(FieldEncryption.EncryptedLength(DocumentReading.MaxFileName))
            .IsRequired();
        _ = entity.Property(x => x.Source).HasMaxLength(20).IsRequired();
        _ = entity.Property(x => x.ReadingJson).HasConversion(FieldEncryption.Converter("Accounts.DocumentReading.ReadingJson")).IsRequired();
        _ = entity.Property(x => x.ProposalJson).HasConversion(FieldEncryption.Converter("Accounts.DocumentReading.ProposalJson"));
        _ = entity.HasIndex(x => new { x.AccountId, x.UserId, x.FileHash });
        _ = entity.HasIndex(x => x.ExpiresAt);
    }
}

public sealed class DocumentRuleConfig : IEntityTypeConfiguration<DocumentRule>
{
    public void Configure(EntityTypeBuilder<DocumentRule> entity)
    {
        _ = entity.ToTable(nameof(DocumentRule), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Kind).HasMaxLength(30).IsRequired();
        _ = entity.Property(x => x.DocumentType).HasMaxLength(20).IsRequired();
        _ = entity.Property(x => x.Supplier)
            .HasConversion(FieldEncryption.Converter("Accounts.DocumentRule.Supplier"))
            .HasMaxLength(FieldEncryption.EncryptedLength(DocumentRule.MaxSupplier))
            .IsRequired();
        _ = entity.Property(x => x.SupplierTaxId)
            .HasConversion(FieldEncryption.Converter("Accounts.DocumentRule.SupplierTaxId"))
            .HasMaxLength(FieldEncryption.EncryptedLength(DocumentRule.MaxTaxId))
            .IsRequired();
        _ = entity.Property(x => x.Text)
            .HasConversion(FieldEncryption.Converter("Accounts.DocumentRule.Text"))
            .HasMaxLength(FieldEncryption.EncryptedLength(DocumentRule.MaxText))
            .IsRequired();
        _ = entity.Property(x => x.ParamsJson).HasConversion(FieldEncryption.Converter("Accounts.DocumentRule.ParamsJson")).IsRequired();
        // read back as UTC, so the API writes it with the Z
        _ = entity.Property(x => x.UpdatedAt).HasConversion(x => x, x => DateTime.SpecifyKind(x, DateTimeKind.Utc));
        _ = entity.HasIndex(x => x.AccountId);
    }
}

public sealed class DocumentRuleRepository(AccountsContext context) : IDocumentRuleRepository
{
    public async Task<IReadOnlyList<DocumentRule>> ListAsync(Guid accountId, CancellationToken cancellationToken)
        => await context.Set<DocumentRule>().AsNoTracking().Where(x => x.AccountId == accountId).OrderByDescending(x => x.UpdatedAt)
            .ToListAsync(cancellationToken);

    public Task<DocumentRule?> GetAsync(Guid accountId, Guid ruleId, CancellationToken cancellationToken)
        => context.Set<DocumentRule>().FirstOrDefaultAsync(x => x.Id == ruleId && x.AccountId == accountId, cancellationToken);

    public void Add(DocumentRule rule) => context.Set<DocumentRule>().Add(rule);

    public void Remove(DocumentRule rule) => context.Set<DocumentRule>().Remove(rule);

    public async Task SaveChangesAsync(CancellationToken cancellationToken) => _ = await context.SaveChangesAsync(cancellationToken);
}

public sealed class DocumentReadingRepository(AccountsContext context) : IDocumentReadingRepository
{
    public Task<DocumentReading?> GetAsync(Guid accountId, Guid userId, Guid readingId, DateTime utcNow, CancellationToken cancellationToken)
        => context.Set<DocumentReading>()
            .FirstOrDefaultAsync(x => x.Id == readingId && x.AccountId == accountId && x.UserId == userId && x.ExpiresAt > utcNow, cancellationToken);

    public Task<DocumentReading?> FindByHashAsync(Guid accountId, Guid userId, string fileHash, DateTime utcNow, CancellationToken cancellationToken)
        => context.Set<DocumentReading>()
            .Where(x => x.AccountId == accountId && x.UserId == userId && x.FileHash == fileHash && x.ExpiresAt > utcNow)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(DocumentReading reading) => context.Set<DocumentReading>().Add(reading);

    public async Task SaveChangesAsync(CancellationToken cancellationToken) => _ = await context.SaveChangesAsync(cancellationToken);

    public async Task DeleteUnusedAsync(Guid accountId, Guid userId, Guid readingId, CancellationToken cancellationToken)
    {
        if (await context.Set<AssistantSession>().AnyAsync(x => x.AccountId == accountId && x.UserId == userId && x.ReadingId == readingId, cancellationToken))
        {
            return;
        }

        await RemoveAsync(context.Set<DocumentReading>().Where(x => x.Id == readingId && x.AccountId == accountId && x.UserId == userId), cancellationToken);
    }

    public Task<int> DeleteExpiredAsync(DateTime utcNow, int take, CancellationToken cancellationToken)
        => RemoveAsync(context.Set<DocumentReading>().Where(x => x.ExpiresAt <= utcNow).OrderBy(x => x.ExpiresAt).Take(take), cancellationToken);

    private async Task<int> RemoveAsync(IQueryable<DocumentReading> query, CancellationToken cancellationToken)
    {
        var rows = await query.ToListAsync(cancellationToken);
        context.Set<DocumentReading>().RemoveRange(rows);
        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // someone deleted one of them meanwhile: what is left goes in the next run
            context.ChangeTracker.Clear();
            return 0;
        }

        return rows.Count;
    }
}

/// <summary>Hourly: removes the readings of documents past 30 days.</summary>
public sealed class DocumentReadingCleanupJob(IServiceScopeFactory scopes, ILogger<DocumentReadingCleanupJob> logger)
    : HourlyCleanupJob(logger, TimeSpan.FromMinutes(4))
{
    private const int Batch = 200;

    protected override string Name => "Document reading cleanup";

    protected override async Task CleanOnceAsync(CancellationToken cancellationToken) => _ = await CleanAsync(DateTime.UtcNow, cancellationToken);

    public async Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var total = 0;
        int removed;
        do
        {
            using var scope = scopes.CreateScope();
            removed = await scope.ServiceProvider.GetRequiredService<IDocumentReadingRepository>().DeleteExpiredAsync(utcNow, Batch, cancellationToken);
            total += removed;
        }
        while (removed == Batch);

        return total;
    }
}
