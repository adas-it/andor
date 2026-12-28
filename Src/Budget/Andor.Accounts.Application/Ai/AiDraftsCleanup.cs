using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai;

public interface IAiDraftsCleanupService
{
    /// <summary>Deletes the drafts past <see cref="AiDraft.Lifetime"/> and their temporary files; returns how many went away.</summary>
    Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken);
}

public sealed class AiDraftsCleanupService(IAiDraftRepository drafts, IAttachmentStorage storage) : IAiDraftsCleanupService
{
    private const int BatchSize = 200;

    public async Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var total = 0;
        IReadOnlyList<AiDraft> expired;
        do
        {
            expired = await drafts.ExpiredAsync(utcNow, BatchSize, cancellationToken);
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
        }
        while (expired.Count == BatchSize);

        return total;
    }
}
