using Andor.Assets.Application;
using Microsoft.EntityFrameworkCore;

namespace Andor.Assets.Infrastructure;

public sealed class AssetsDataEraser(AssetsContext context, IAssetAttachmentStorage storage) : IAssetsDataEraser
{
    public async Task EraseAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var attachments = await context.AssetAttachments
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

        foreach (var attachment in attachments)
        {
            await storage.DeleteAsync(attachment.BlobName, cancellationToken);
        }

        context.AssetAttachments.RemoveRange(attachments);

        var assetIds = await context.Assets
            .Where(x => x.AccountId == accountId)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        if (assetIds.Count > 0)
        {
            var valuations = await context.AssetValuations
                .Where(x => assetIds.Contains(x.AssetId))
                .ToListAsync(cancellationToken);
            context.AssetValuations.RemoveRange(valuations);
        }

        var notes = await context.AssetNotes
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);
        context.AssetNotes.RemoveRange(notes);

        var targets = await context.BrokerPartTargets
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);
        context.BrokerPartTargets.RemoveRange(targets);

        var parts = await context.BrokerParts
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);
        context.BrokerParts.RemoveRange(parts);

        var entries = await context.BrokerEntries
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);
        context.BrokerEntries.RemoveRange(entries);

        var assets = await context.Assets
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);
        foreach (var asset in assets)
        {
            if (!string.IsNullOrWhiteSpace(asset.CoverBlobName))
            {
                await storage.DeleteAsync(asset.CoverBlobName, cancellationToken);
            }
        }
        context.Assets.RemoveRange(assets);

        _ = await context.SaveChangesAsync(cancellationToken);
    }
}
