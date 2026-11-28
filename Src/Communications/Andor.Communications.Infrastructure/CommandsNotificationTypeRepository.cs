using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;
using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Andor.Communications.Infrastructure;

/// <summary>
/// Read paths are cached (untracked) because every send resolves its type and templates; writes go
/// through <see cref="GetForUpdateAsync"/>, which always reads a tracked copy from the database.
/// </summary>
public class CommandsNotificationTypeRepository(CommunicationContext context, IMemoryCache cache)
    : ICommandsNotificationTypeRepository
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(1);

    protected readonly DbSet<NotificationType> DbSet = context.Set<NotificationType>();

    public async Task<NotificationType?> GetByIdAsync(NotificationTypeId id, CancellationToken cancellationToken)
    {
        var cacheKey = CacheKey(id);
        if (cache.TryGetValue(cacheKey, out NotificationType? cached) && cached is not null)
        {
            return cached;
        }

        var entity = await WithChildren().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is not null)
        {
            cache.Set(cacheKey, entity, CacheDuration);
        }

        return entity;
    }

    public async Task<NotificationType?> GetByKeyAsync(string key, CancellationToken cancellationToken)
    {
        var normalized = NotificationType.NormalizeKey(key);
        if (cache.TryGetValue(KeyCacheKey(normalized), out NotificationTypeId id))
        {
            return await GetByIdAsync(id, cancellationToken);
        }

        var entity = await WithChildren().AsNoTracking().FirstOrDefaultAsync(x => x.Key == normalized, cancellationToken);
        if (entity is not null)
        {
            cache.Set(KeyCacheKey(normalized), entity.Id, CacheDuration);
            cache.Set(CacheKey(entity.Id), entity, CacheDuration);
        }

        return entity;
    }

    public Task<NotificationType?> GetForUpdateAsync(NotificationTypeId id, CancellationToken cancellationToken)
        => WithChildren().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> KeyExistsAsync(string key, CancellationToken cancellationToken)
    {
        var normalized = NotificationType.NormalizeKey(key);
        return DbSet.AnyAsync(x => x.Key == normalized, cancellationToken);
    }

    public async Task<IReadOnlyList<NotificationType>> ListAsync(CancellationToken cancellationToken)
        => await WithChildren().AsNoTracking().OrderBy(x => x.Key).ToListAsync(cancellationToken);

    public async Task PersistAsync(NotificationType entity, CancellationToken cancellationToken)
    {
        if (context.Entry(entity).State == EntityState.Detached)
        {
            _ = DbSet.Add(entity);
        }

        await context.SaveChangesAsync(cancellationToken);

        cache.Remove(CacheKey(entity.Id));
        cache.Remove(KeyCacheKey(entity.Key));
    }

    private IQueryable<NotificationType> WithChildren()
        => DbSet.Include(x => x.Templates).Include(x => x.SelectionRules).AsSplitQuery();

    private static string CacheKey(NotificationTypeId id) => $"NotificationType:{id.Value}";

    private static string KeyCacheKey(string key) => $"NotificationType:key:{key}";
}

/// <summary>Notifications are never cached: their delivery status is what retries are decided on.</summary>
public class CommandsNotificationRepository(CommunicationContext context) : ICommandsNotificationRepository
{
    protected readonly DbSet<Notification> DbSet = context.Set<Notification>();

    public Task<Notification?> GetByIdAsync(NotificationId id, CancellationToken cancellationToken)
        => DbSet.Include(x => x.Deliveries).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<Notification?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken)
        => DbSet.Include(x => x.Deliveries).FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<(IReadOnlyList<Notification> Items, int Total)> SearchAsync(
        NotificationSearchCriteria criteria, int page, int perPage, CancellationToken cancellationToken)
    {
        var query = DbSet.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(criteria.TypeKey))
        {
            query = query.Where(x => x.TypeKey == criteria.TypeKey);
        }

        if (criteria.Status is { } status)
        {
            query = query.Where(x => x.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Trigger))
        {
            query = query.Where(x => x.Trigger == criteria.Trigger);
        }

        if (criteria.CreatedSince is { } since)
        {
            query = query.Where(x => x.CreatedAt >= since);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Recipient))
        {
            var recipient = criteria.Recipient;
            query = Guid.TryParse(recipient, out var recipientGuid)
                ? query.Where(x => x.RecipientId == Andor.Communications.Domain.Users.ValueObjects.RecipientId.Load(recipientGuid))
                : query.Where(x => x.RecipientEmail != null && x.RecipientEmail.Contains(recipient));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * perPage)
            .Take(perPage)
            .Include(x => x.Deliveries)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task PersistAsync(Notification entity, CancellationToken cancellationToken)
    {
        if (context.Entry(entity).State == EntityState.Detached)
        {
            _ = DbSet.Add(entity);
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
