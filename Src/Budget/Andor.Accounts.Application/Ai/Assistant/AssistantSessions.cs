using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai.Assistant;

/// <summary>Larito's sessions: private to the user who had the conversation, in one account.</summary>
public interface IAssistantSessionRepository
{
    /// <summary>The newest sessions of the user in the account that are still inside their lifetime.</summary>
    Task<IReadOnlyList<AssistantSession>> ListAsync(Guid accountId, Guid userId, DateTime utcNow, CancellationToken cancellationToken);

    Task<AssistantSession?> GetAsync(Guid accountId, Guid userId, Guid sessionId, DateTime utcNow, CancellationToken cancellationToken);

    void Add(AssistantSession session);

    void Remove(AssistantSession session);

    /// <summary>
    /// What the cleanup removes: sessions past their lifetime and, per user and account, the ones beyond the newest
    /// <see cref="AssistantSession.MaxPerUser"/>.
    /// </summary>
    Task<IReadOnlyList<AssistantSession>> ToCleanAsync(DateTime utcNow, int take, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
