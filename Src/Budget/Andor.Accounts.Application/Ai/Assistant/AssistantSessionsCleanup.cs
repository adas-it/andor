using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai.Assistant;

public interface IAssistantSessionsCleanupService
{
    /// <summary>
    /// Deletes the sessions past <see cref="AssistantSession.Lifetime"/> and, per user and account, the ones beyond the newest
    /// <see cref="AssistantSession.MaxPerUser"/>; returns how many went away.
    /// </summary>
    Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken);
}

public sealed class AssistantSessionsCleanupService(IAssistantSessionRepository sessions) : IAssistantSessionsCleanupService
{
    private const int BatchSize = 200;

    public async Task<int> CleanAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            var batch = await sessions.ToCleanAsync(utcNow, BatchSize, cancellationToken);
            if (batch.Count == 0)
            {
                return total;
            }

            var removed = await sessions.DeleteManyAsync(batch, cancellationToken);
            total += removed;
            // nothing removed (a conflict that did not go away): the next run tries again, this one does not loop
            if (removed == 0 || batch.Count < BatchSize)
            {
                return total;
            }
        }
    }
}
