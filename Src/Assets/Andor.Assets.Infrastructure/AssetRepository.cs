using System.Text.Json;
using Andor.Assets.Application;
using Andor.Assets.Domain;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Andor.Assets.Infrastructure;

public sealed class AssetRepository(AssetsContext context) : IAssetRepository
{
    public async Task<List<Asset>> ListByAccountAsync(Guid accountId, bool includeArchived, CancellationToken cancellationToken)
        => await context.Assets
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.Valuations)
            .Include(x => x.Attachments)
            .Include(x => x.AssetNotes)
            .Where(x => x.AccountId == accountId && (includeArchived || !x.Archived))
            .OrderBy(x => x.Archived)
            .ThenByDescending(x => x.IsFavorite)
            .ThenBy(x => x.Type)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);

    public async Task<Asset?> GetByIdAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken)
        => await context.Assets
            .AsSplitQuery()
            .Include(x => x.Valuations)
            .Include(x => x.Attachments)
            .Include(x => x.AssetNotes)
            .FirstOrDefaultAsync(x => x.AccountId == accountId && x.Id == assetId, cancellationToken);

    public async Task<List<Asset>> GetByIdsAsync(Guid accountId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await context.Assets
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && ids.Contains(x.Id))
            .ToListAsync(cancellationToken);
    }

    public Task<int> CountActiveAsync(Guid accountId, CancellationToken cancellationToken)
        => context.Assets.CountAsync(x => x.AccountId == accountId && !x.Archived, cancellationToken);

    public async Task AddAsync(Asset asset, CancellationToken cancellationToken)
        => await context.Assets.AddAsync(asset, cancellationToken);

    public async Task AddAttachmentAsync(AssetAttachment attachment, CancellationToken cancellationToken)
        => await context.AssetAttachments.AddAsync(attachment, cancellationToken);

    public Task<AssetAttachment?> GetAttachmentAsync(Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken)
        => context.AssetAttachments
            .FirstOrDefaultAsync(x => x.AccountId == accountId && x.AssetId == assetId && x.Id == attachmentId, cancellationToken);

    public Task DeleteAttachmentAsync(AssetAttachment attachment, CancellationToken cancellationToken)
    {
        context.AssetAttachments.Remove(attachment);
        return Task.CompletedTask;
    }

    public async Task AddNoteAsync(AssetNote note, CancellationToken cancellationToken)
        => await context.AssetNotes.AddAsync(note, cancellationToken);

    public Task<AssetNote?> GetNoteAsync(Guid accountId, Guid assetId, Guid noteId, CancellationToken cancellationToken)
        => context.AssetNotes
            .FirstOrDefaultAsync(x => x.AccountId == accountId && x.AssetId == assetId && x.Id == noteId, cancellationToken);

    public Task DeleteNoteAsync(AssetNote note, CancellationToken cancellationToken)
    {
        context.AssetNotes.Remove(note);
        return Task.CompletedTask;
    }

    public async Task EnqueueAssetDeletedEventAsync(Guid accountId, Guid assetId, Guid userId, DateTime utcNow, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            AccountId = accountId,
            AssetId = assetId,
            UserId = userId,
            OccurredOn = utcNow,
        });
        await context.OutboxMessages.AddAsync(new OutboxMessage
        {
            Type = "AssetDeletedEvent",
            Content = payload,
            OccurredOn = new DateTimeOffset(utcNow, TimeSpan.Zero),
        }, cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
        => context.SaveChangesAsync(cancellationToken);

    public Task DeleteAsync(Asset asset, CancellationToken cancellationToken)
    {
        context.Assets.Remove(asset);
        return Task.CompletedTask;
    }
}
