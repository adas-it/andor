using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai.Assistant;

/// <summary>Larito's sessions: private to the user who had the conversation, in one account.</summary>
public interface IAssistantSessionRepository
{
    /// <summary>The newest sessions of the user in the account that are still inside their lifetime (without the messages).</summary>
    Task<IReadOnlyList<AssistantSessionHead>> ListAsync(Guid accountId, Guid userId, DateTime utcNow, CancellationToken cancellationToken);

    Task<AssistantSession?> GetAsync(Guid accountId, Guid userId, Guid sessionId, DateTime utcNow, CancellationToken cancellationToken);

    /// <summary>
    /// Loads the stored state again: a question answered meanwhile in the same session is not overwritten. False when
    /// the session is gone (deleted, trimmed) meanwhile.
    /// </summary>
    Task<bool> RefreshAsync(AssistantSession session, CancellationToken cancellationToken);

    /// <summary>Deletes the sessions of the user in the account beyond the newest <paramref name="keep"/> (right away, without loading them).</summary>
    Task TrimAsync(Guid accountId, Guid userId, int keep, CancellationToken cancellationToken);

    void Add(AssistantSession session);

    /// <summary>Deletes one session of the user; false when it does not exist. Never fails on a concurrent write.</summary>
    Task<bool> DeleteAsync(Guid accountId, Guid userId, Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Deletes sessions by id; returns how many were removed.</summary>
    Task<int> DeleteManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// What the cleanup removes: sessions past their lifetime and, per user and account, the ones beyond the newest
    /// <see cref="AssistantSession.MaxPerUser"/>.
    /// </summary>
    Task<IReadOnlyList<Guid>> ToCleanAsync(DateTime utcNow, int take, CancellationToken cancellationToken);

    /// <summary>False when the session was changed by someone else meanwhile (the caller refreshes and tries again).</summary>
    Task<bool> SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>A session in the list: no messages.</summary>
public sealed record AssistantSessionHead(Guid Id, string Title, DateTime UpdatedAt);
