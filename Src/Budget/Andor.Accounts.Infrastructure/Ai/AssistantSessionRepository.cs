using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Infrastructure.Context;
using Andor.Foundation.Infrastructure.Encryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure.Ai;

public sealed class AssistantSessionConfig : IEntityTypeConfiguration<AssistantSession>
{
    public void Configure(EntityTypeBuilder<AssistantSession> entity)
    {
        _ = entity.ToTable(nameof(AssistantSession), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Title)
            .HasConversion(FieldEncryption.Converter("Accounts.AssistantSession.Title"))
            .HasMaxLength(FieldEncryption.EncryptedLength(AssistantSession.MaxTitleLength))
            .IsRequired();
        // JSON of the messages: unbounded, like the other JSON snapshots
        _ = entity.Property(x => x.MessagesJson)
            .HasConversion(FieldEncryption.Converter("Accounts.AssistantSession.MessagesJson"))
            .IsRequired();
        _ = entity.Property(x => x.Version).IsConcurrencyToken();
        // read back as UTC, so the API writes them with the Z
        _ = entity.Property(x => x.CreatedAt).HasConversion(x => x, x => DateTime.SpecifyKind(x, DateTimeKind.Utc));
        _ = entity.Property(x => x.UpdatedAt).HasConversion(x => x, x => DateTime.SpecifyKind(x, DateTimeKind.Utc));
        _ = entity.HasIndex(x => new { x.AccountId, x.UserId, x.UpdatedAt });
        _ = entity.HasIndex(x => x.UpdatedAt);
    }
}

public sealed class AssistantSessionRepository(AccountsContext context) : IAssistantSessionRepository
{
    public async Task<IReadOnlyList<AssistantSessionHead>> ListAsync(Guid accountId, Guid userId, DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var oldest = utcNow - AssistantSession.Lifetime;
        return await context.Set<AssistantSession>().AsNoTracking()
            .Where(x => x.AccountId == accountId && x.UserId == userId && x.UpdatedAt > oldest)
            .OrderByDescending(x => x.UpdatedAt)
            .Take(AssistantSession.MaxPerUser)
            .Select(x => new AssistantSessionHead(x.Id, x.Title, x.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    public Task<AssistantSession?> GetAsync(Guid accountId, Guid userId, Guid sessionId, DateTime utcNow, CancellationToken cancellationToken)
    {
        var oldest = utcNow - AssistantSession.Lifetime;
        return context.Set<AssistantSession>()
            .FirstOrDefaultAsync(x => x.Id == sessionId && x.AccountId == accountId && x.UserId == userId && x.UpdatedAt > oldest,
                cancellationToken);
    }

    public async Task<bool> RefreshAsync(AssistantSession session, CancellationToken cancellationToken)
    {
        if (!await context.Set<AssistantSession>().AsNoTracking().AnyAsync(x => x.Id == session.Id, cancellationToken))
        {
            context.Entry(session).State = EntityState.Detached;
            return false;
        }

        await context.Entry(session).ReloadAsync(cancellationToken);
        return true;
    }

    public async Task TrimAsync(Guid accountId, Guid userId, int keep, CancellationToken cancellationToken)
    {
        var extra = await context.Set<AssistantSession>()
            .Where(x => x.AccountId == accountId && x.UserId == userId)
            .OrderByDescending(x => x.UpdatedAt)
            .Skip(keep)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        _ = await DeleteManyAsync(extra, cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid accountId, Guid userId, Guid sessionId, CancellationToken cancellationToken)
        => await RemoveWhereAsync(x => x.Id == sessionId && x.AccountId == accountId && x.UserId == userId, cancellationToken) > 0;

    public Task<int> DeleteManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        => ids.Count == 0 ? Task.FromResult(0) : RemoveWhereAsync(x => ids.Contains(x.Id), cancellationToken);

    /// <summary>
    /// Deletes and saves right away. A session written meanwhile (its version changed) makes the save conflict: the rows
    /// are loaded again and the delete is repeated, so a delete never silently stays undone.
    /// </summary>
    private async Task<int> RemoveWhereAsync(System.Linq.Expressions.Expression<Func<AssistantSession, bool>> where,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var rows = await context.Set<AssistantSession>().Where(where).ToListAsync(cancellationToken);
            if (rows.Count == 0)
            {
                return 0;
            }

            context.Set<AssistantSession>().RemoveRange(rows);
            try
            {
                _ = await context.SaveChangesAsync(cancellationToken);
                return rows.Count;
            }
            catch (DbUpdateConcurrencyException)
            {
                foreach (var row in rows)
                {
                    context.Entry(row).State = EntityState.Detached;
                }
            }
        }

        return 0;
    }

    public void Add(AssistantSession session) => context.Set<AssistantSession>().Add(session);

    public async Task<IReadOnlyList<Guid>> ToCleanAsync(DateTime utcNow, int take, CancellationToken cancellationToken)
    {
        var oldest = utcNow - AssistantSession.Lifetime;
        var sessions = context.Set<AssistantSession>();
        return await sessions
            .Where(x => x.UpdatedAt <= oldest
                        || sessions.Count(o => o.AccountId == x.AccountId && o.UserId == x.UserId && o.UpdatedAt > x.UpdatedAt) >= AssistantSession.MaxPerUser)
            .OrderBy(x => x.UpdatedAt)
            .Take(take)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            _ = await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}

/// <summary>Hourly: removes the sessions of Larito past 30 days and, per user and account, the ones beyond the newest 10.</summary>
public sealed class AssistantSessionCleanupJob(IServiceScopeFactory scopes, ILogger<AssistantSessionCleanupJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _ = await CleanAsync(DateTime.UtcNow, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Assistant session cleanup failed; retrying on the next run");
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
            var sessions = scope.ServiceProvider.GetRequiredService<IAssistantSessionRepository>();
            var batch = await sessions.ToCleanAsync(utcNow, 200, cancellationToken);
            if (batch.Count == 0)
            {
                return total;
            }

            var removed = await sessions.DeleteManyAsync(batch, cancellationToken);
            total += removed;
            // nothing removed (a conflict that did not go away): the next run tries again, this one does not loop
            if (removed == 0 || batch.Count < 200)
            {
                return total;
            }
        }
    }
}
