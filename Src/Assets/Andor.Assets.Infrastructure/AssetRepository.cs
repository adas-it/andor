using Andor.Assets.Application;
using Andor.Assets.Domain;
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
            .Where(x => x.AccountId == accountId && (includeArchived || !x.Archived))
            .OrderBy(x => x.Archived)
            .ThenBy(x => x.Type)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);

    public async Task<Asset?> GetByIdAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken)
        => await context.Assets
            .AsSplitQuery()
            .Include(x => x.Valuations)
            .Include(x => x.Attachments)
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

    public Task SaveChangesAsync(CancellationToken cancellationToken)
        => context.SaveChangesAsync(cancellationToken);

    public Task DeleteAsync(Asset asset, CancellationToken cancellationToken)
    {
        context.Assets.Remove(asset);
        return Task.CompletedTask;
    }
}
