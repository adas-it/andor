using System.Collections.Concurrent;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Accounts.Infrastructure.Context;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Infrastructure;

public sealed class AttachmentStorageOptions
{
    public const string SectionName = "Attachments";

    /// <summary>From the <c>movements-blob-connection</c> secret (ConfigVault).</summary>
    public string? ConnectionString { get; set; }

    public string ContainerName { get; set; } = "movement-attachments";
}

/// <summary>Private container; files are only served through the API (never a public URL).</summary>
public sealed class AzureBlobAttachmentStorage(IOptions<AttachmentStorageOptions> options) : IAttachmentStorage
{
    private readonly BlobContainerClient _container = new(options.Value.ConnectionString, options.Value.ContainerName);
    private int _created;

    private async Task<BlobContainerClient> ContainerAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _created, 1) == 0)
        {
            _ = await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        }

        return _container;
    }

    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var blob = (await ContainerAsync(cancellationToken)).GetBlobClient(blobName);
        _ = await blob.UploadAsync(content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } },
            cancellationToken);
    }

    public async Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken)
    {
        var blob = (await ContainerAsync(cancellationToken)).GetBlobClient(blobName);
        if (!await blob.ExistsAsync(cancellationToken))
        {
            return null;
        }

        return await blob.OpenReadAsync(cancellationToken: cancellationToken);
    }

    public async Task DeleteAsync(string blobName, CancellationToken cancellationToken)
        => _ = await (await ContainerAsync(cancellationToken)).GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);
}

/// <summary>Used when no blob connection is configured (local runs and tests). Files live only in the process.</summary>
public sealed class InMemoryAttachmentStorage : IAttachmentStorage
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new();

    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        _files[blobName] = buffer.ToArray();
    }

    public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken)
        => Task.FromResult<Stream?>(_files.TryGetValue(blobName, out var bytes) ? new MemoryStream(bytes, false) : null);

    public Task DeleteAsync(string blobName, CancellationToken cancellationToken)
    {
        _ = _files.TryRemove(blobName, out _);
        return Task.CompletedTask;
    }
}

public sealed class AttachmentQueries(AccountsContext context) : IAttachmentQueries
{
    public Task<FinancialMovementAttachment?> GetAsync(AccountId accountId, Guid attachmentId, CancellationToken cancellationToken)
        => context.Set<FinancialMovementAttachment>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == attachmentId && x.AccountId == accountId.Value, cancellationToken);

    public async Task<long> UsedBytesAsync(Guid billingOwnerId, CancellationToken cancellationToken)
    {
        var accountIds = (await context.Set<Account>().IgnoreQueryFilters()
                .Where(x => x.BillingOwnerUserId == billingOwnerId).Select(x => x.Id)
                .ToListAsync(cancellationToken))
            .Select(id => id.Value)
            .ToList();
        return await context.Set<FinancialMovementAttachment>()
            .Where(x => accountIds.Contains(x.AccountId))
            .SumAsync(x => (long?)x.SizeBytes, cancellationToken) ?? 0;
    }
}

/// <summary>
/// Removes for good the movements that stayed in the trash for more than 30 days: lines, history, attachments and
/// their files. Runs every 6 hours, in batches.
/// </summary>
public sealed class FinancialMovementPurgeJob(IServiceScopeFactory scopes, IAttachmentStorage storage, ILogger<FinancialMovementPurgeJob> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var purged = await PurgeAsync(DateTime.UtcNow, stoppingToken);
                if (purged > 0)
                {
                    logger.LogInformation("Purged {Count} movements from the trash", purged);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Movement trash purge failed; retrying on the next run");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Purges what is due at <paramref name="utcNow"/>; returns how many movements went away.</summary>
    public async Task<int> PurgeAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var limit = utcNow.AddDays(-FinancialMovement.TrashDays);
        var month = new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var total = 0;
        while (true)
        {
            using var scope = scopes.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            var movements = await context.Set<FinancialMovement>().IgnoreQueryFilters()
                .Include(x => x.Lines)
                .Where(x => x.IsDeleted && x.DeletedAt != null && x.DeletedAt < limit)
                // the deleted month of an active recurrence is what keeps it from being generated again, until that month is over
                .Where(x => x.RecurrenceId == null || x.Date < month ||
                            !context.Set<RecurringMovement>().Any(r => r.Id == x.RecurrenceId && r.IsActive))
                .OrderBy(x => x.DeletedAt)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (movements.Count == 0)
            {
                return total;
            }

            // the children (the fee of a card cash advance) go with their parent: the self reference has no database cascade
            var due = movements.Count;
            await AddChildrenAsync(context, movements, cancellationToken);
            var ids = movements.Select(x => x.Id.Value).ToList();
            var attachments = await context.Set<FinancialMovementAttachment>().Where(x => ids.Contains(x.FinancialMovementId))
                .ToListAsync(cancellationToken);
            // the "deleted" event stays (name and value in its state) until the 12-month account history retention
            var events = await context.Set<FinancialMovementEvent>()
                .Where(x => ids.Contains(x.FinancialMovementId) && x.Action != MovementEventAction.Deleted)
                .ToListAsync(cancellationToken);

            context.RemoveRange(attachments);
            context.RemoveRange(events);
            context.RemoveRange(movements);
            _ = await context.SaveChangesAsync(cancellationToken);

            foreach (var attachment in attachments)
            {
                await storage.DeleteAsync(attachment.BlobName, cancellationToken);
            }

            total += movements.Count;
            if (due < BatchSize)
            {
                return total;
            }
        }
    }

    /// <summary>Adds the children of the movements being purged (whatever their state), and theirs, not listed yet.</summary>
    private static async Task AddChildrenAsync(AccountsContext context, List<FinancialMovement> movements, CancellationToken cancellationToken)
    {
        var parents = movements.Select(x => (FinancialMovementId?)x.Id).ToList();
        while (parents.Count > 0)
        {
            var listed = movements.Select(x => x.Id).ToHashSet();
            var children = (await context.Set<FinancialMovement>().IgnoreQueryFilters()
                    .Include(x => x.Lines)
                    .Where(x => parents.Contains(x.ParentMovementId))
                    .ToListAsync(cancellationToken))
                .Where(x => !listed.Contains(x.Id))
                .ToList();
            movements.AddRange(children);
            parents = children.Select(x => (FinancialMovementId?)x.Id).ToList();
        }
    }
}
