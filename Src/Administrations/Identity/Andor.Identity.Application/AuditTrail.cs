using System.Threading.Channels;
using Andor.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Identity.Application;

/// <summary>What to write to the audit trail. Never put secrets in <paramref name="Details"/>.</summary>
public sealed record AuditRecord(
    string Category,
    string Action,
    string Outcome,
    Guid? ActorId = null,
    string? ActorName = null,
    string? TargetType = null,
    string? TargetId = null,
    string? TargetName = null,
    string? Details = null);

/// <summary>Domain/application event published when an auditable Identity action occurs.</summary>
public sealed record AuditEvent(AuditRecord Record, DateTime OccurredAt);

/// <summary>
/// Publishes audit events without performing synchronous database writes inside commands or controllers.
/// Consumed asynchronously by the dedicated audit consumer.
/// </summary>
public interface IAuditEventPublisher
{
    Task PublishAsync(AuditRecord record, CancellationToken cancellationToken = default);

    Task PublishResultAsync(
        string category,
        string action,
        AccountResult result,
        Guid actorId,
        string? targetType = null,
        string? targetId = null,
        string? targetName = null,
        string? details = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Non-blocking in-process event bus for Identity audit events, drained by <c>IdentityAuditConsumer</c>.</summary>
public sealed class ChannelAuditEventPublisher(TimeProvider timeProvider) : IAuditEventPublisher
{
    private readonly Channel<AuditEvent> _channel = Channel.CreateUnbounded<AuditEvent>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
    });

    public ChannelReader<AuditEvent> Reader => _channel.Reader;

    public Task PublishAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        _ = _channel.Writer.TryWrite(new AuditEvent(record, timeProvider.GetUtcNow().UtcDateTime));
        return Task.CompletedTask;
    }

    public Task PublishResultAsync(
        string category,
        string action,
        AccountResult result,
        Guid actorId,
        string? targetType = null,
        string? targetId = null,
        string? targetName = null,
        string? details = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        return PublishAsync(AuditTrail.ToResultRecord(category, action, result, actorId, targetType, targetId, targetName, details), cancellationToken);
    }

    public void Complete() => _channel.Writer.TryComplete();
}

public sealed record AuditFilter(
    string? Category = null,
    string? Outcome = null,
    string? Search = null,
    DateTime? From = null,
    DateTime? To = null,
    int Page = 1,
    int PageSize = AuditTrail.DefaultPageSize);

public sealed record AuditPage(IReadOnlyList<AuditEntry> Items, int Total, int Page, int PageSize);

/// <summary>
/// Append-only audit trail of authentication events and administrative actions of the identity context.
/// Writing is best effort: a failure to audit is logged and never breaks the operation being audited.
/// </summary>
public sealed class AuditTrail(IIdentityDbContext db, TimeProvider timeProvider, ILogger<AuditTrail>? logger = null) : IAuditEventPublisher
{
    public const int DefaultPageSize = 25;
    public const int MaximumPageSize = 200;

    private const int MaximumNameLength = 256;
    private const int MaximumIdLength = 128;
    private const int MaximumDetailsLength = 512;

    public Task PublishAsync(AuditRecord record, CancellationToken cancellationToken = default)
        => RecordAsync(record, cancellationToken);

    public Task PublishResultAsync(
        string category,
        string action,
        AccountResult result,
        Guid actorId,
        string? targetType = null,
        string? targetId = null,
        string? targetName = null,
        string? details = null,
        CancellationToken cancellationToken = default)
        => RecordResultAsync(category, action, result, actorId, targetType, targetId, targetName, details, cancellationToken);

    public Task RecordAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        return WriteAsync(new AuditEvent(record, timeProvider.GetUtcNow().UtcDateTime), cancellationToken);
    }

    public async Task WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        var record = auditEvent.Record;

        AuditEntry? entry = null;
        try
        {
            var actorName = Truncate(record.ActorName, MaximumNameLength);
            if (actorName is null && record.ActorId is { } actorId && actorId != Guid.Empty)
            {
                actorName = await db.Users.AsNoTracking()
                    .Where(user => user.Id == actorId)
                    .Select(user => user.UserName)
                    .SingleOrDefaultAsync(cancellationToken);
            }

            var targetName = Truncate(record.TargetName, MaximumNameLength);
            if (targetName is null && record.TargetType == "user" && Guid.TryParse(record.TargetId, out var targetUserId))
            {
                targetName = await db.Users.AsNoTracking()
                    .Where(user => user.Id == targetUserId)
                    .Select(user => user.UserName)
                    .SingleOrDefaultAsync(cancellationToken);
            }

            entry = new AuditEntry
            {
                Id = Guid.NewGuid(),
                OccurredAt = auditEvent.OccurredAt,
                Category = record.Category,
                Action = record.Action,
                Outcome = record.Outcome,
                ActorId = record.ActorId is { } id && id != Guid.Empty ? id : null,
                ActorName = actorName,
                TargetType = Truncate(record.TargetType, 64),
                TargetId = Truncate(record.TargetId, MaximumIdLength),
                TargetName = Truncate(targetName, MaximumNameLength),
                Details = Truncate(record.Details, MaximumDetailsLength),
            };
            _ = db.AuditEntries.Add(entry);
            _ = await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger?.LogWarning(exception, "The audit entry {Action} could not be written.", record.Action);
            if (entry is not null)
            {
                try
                {
                    _ = db.AuditEntries.Remove(entry); // detach the failed entry so it cannot poison the caller's next save
                }
                catch (Exception cleanup) when (cleanup is not OperationCanceledException)
                {
                    logger?.LogDebug(cleanup, "The failed audit entry could not be detached.");
                }
            }
        }
    }

    internal static AuditRecord ToResultRecord(
        string category,
        string action,
        AccountResult result,
        Guid actorId,
        string? targetType = null,
        string? targetId = null,
        string? targetName = null,
        string? details = null)
    {
        var failureOutcome = result.Outcome == AccountOutcome.Forbidden ? AuditOutcomes.Denied : AuditOutcomes.Failure;
        var outcome = result.Succeeded ? AuditOutcomes.Success : failureOutcome;
        if (!result.Succeeded && result.Errors.Count > 0)
        {
            var codes = string.Join(",", result.Errors);
            details = string.IsNullOrWhiteSpace(details) ? codes : $"{details}; {codes}";
        }

        return new AuditRecord(category, action, outcome, actorId, null, targetType, targetId, targetName, details);
    }

    /// <summary>
    /// Records the outcome of an administrative operation: success, <c>denied</c> when the caller was not allowed
    /// (for example an attempted elevation) or <c>failure</c> for any other rejection. Error codes go into the details.
    /// </summary>
    public Task RecordResultAsync(
        string category,
        string action,
        AccountResult result,
        Guid actorId,
        string? targetType = null,
        string? targetId = null,
        string? targetName = null,
        string? details = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        return RecordAsync(ToResultRecord(category, action, result, actorId, targetType, targetId, targetName, details), cancellationToken);
    }

    /// <summary>Newest first; every filter is optional.</summary>
    public async Task<AuditPage> ListAsync(AuditFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaximumPageSize);
        var query = db.AuditEntries.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            var category = filter.Category.Trim();
            query = query.Where(entry => entry.Category == category);
        }

        if (!string.IsNullOrWhiteSpace(filter.Outcome))
        {
            var outcome = filter.Outcome.Trim();
            query = query.Where(entry => entry.Outcome == outcome);
        }

        if (filter.From is { } from)
        {
            var fromUtc = ToUtc(from);
            query = query.Where(entry => entry.OccurredAt >= fromUtc);
        }

        if (filter.To is { } to)
        {
            var toUtc = ToUtc(to);
            query = query.Where(entry => entry.OccurredAt <= toUtc);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(entry =>
                entry.Action.Contains(term)
                || (entry.ActorName != null && entry.ActorName.Contains(term))
                || (entry.TargetName != null && entry.TargetName.Contains(term))
                || (entry.TargetId != null && entry.TargetId.Contains(term))
                || (entry.Details != null && entry.Details.Contains(term)));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new AuditPage(items, total, page, pageSize);
    }

    private static DateTime ToUtc(DateTime value)
        => value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();

    private static string? Truncate(string? value, int maximum)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        value = value.Trim();
        return value.Length <= maximum ? value : value[..maximum];
    }
}
