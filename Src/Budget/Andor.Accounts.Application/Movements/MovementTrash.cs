using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Application.Movements;

/// <summary>
/// One batch removed for good. <paramref name="Due"/>: how many were past their time; <paramref name="Removed"/>: those and
/// the children that went with them; <paramref name="BlobNames"/>: the files of their attachments, still in the storage.
/// </summary>
public sealed record MovementTrashBatch(int Due, int Removed, IReadOnlyList<string> BlobNames);

public interface IMovementTrashRepository
{
    /// <summary>
    /// Removes and saves up to <paramref name="take"/> movements deleted before <paramref name="deletedBefore"/>: lines, history
    /// and attachments. A deleted month of an active recurrence stays until that month is before <paramref name="currentMonth"/>.
    /// </summary>
    Task<MovementTrashBatch> RemoveAsync(DateTime deletedBefore, DateTime currentMonth, int take, CancellationToken cancellationToken);
}

/// <summary>The trash of the movements: what stays there more than <see cref="FinancialMovement.TrashDays"/> days goes away for good.</summary>
public interface IMovementTrashService
{
    /// <summary>Purges what is due at <paramref name="utcNow"/>, files included; returns how many movements went away.</summary>
    Task<int> PurgeAsync(DateTime utcNow, CancellationToken cancellationToken);
}

public sealed class MovementTrashService(IMovementTrashRepository trash, IAttachmentStorage storage) : IMovementTrashService
{
    private const int BatchSize = 200;

    public async Task<int> PurgeAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var deletedBefore = utcNow.AddDays(-FinancialMovement.TrashDays);
        var currentMonth = new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var total = 0;
        MovementTrashBatch batch;
        do
        {
            batch = await trash.RemoveAsync(deletedBefore, currentMonth, BatchSize, cancellationToken);
            foreach (var blobName in batch.BlobNames)
            {
                await storage.DeleteAsync(blobName, cancellationToken);
            }

            total += batch.Removed;
        }
        while (batch.Due == BatchSize);

        return total;
    }
}
