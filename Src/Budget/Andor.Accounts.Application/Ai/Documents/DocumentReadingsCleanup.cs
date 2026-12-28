using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai.Documents;

public interface IDocumentReadingsCleanupService
{
    /// <summary>Deletes the readings past <see cref="DocumentReading.Lifetime"/>; returns how many went away.</summary>
    Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken);
}

public sealed class DocumentReadingsCleanupService(IDocumentReadingRepository readings) : IDocumentReadingsCleanupService
{
    private const int BatchSize = 200;

    public async Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var total = 0;
        int removed;
        do
        {
            removed = await readings.DeleteExpiredAsync(utcNow, BatchSize, cancellationToken);
            total += removed;
        }
        while (removed == BatchSize);

        return total;
    }
}
