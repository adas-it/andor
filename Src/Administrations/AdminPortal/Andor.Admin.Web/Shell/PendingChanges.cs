namespace Andor.Admin.Web.Shell;

/// <summary>Configuration model: pending → saved. Saving applies the changes immediately.</summary>
public enum ChangeState
{
    NoChanges,
    Unsaved,
}

public interface IPendingChanges
{
    ChangeState State { get; }

    int PendingCount { get; }

    event Action? Changed;

    Task UndoAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Per-circuit, in-memory POC stub. The real implementation calls the Config API, which owns the change set.
/// </summary>
public sealed class InMemoryPendingChanges : IPendingChanges
{
    public ChangeState State { get; private set; } = ChangeState.NoChanges;

    public int PendingCount { get; private set; }

    public event Action? Changed;

    /// <summary>Records a local change (used by editors until the API exists).</summary>
    public void Track(int count = 1)
    {
        PendingCount += count;
        Set(ChangeState.Unsaved);
    }

    public Task UndoAsync(CancellationToken cancellationToken = default)
    {
        PendingCount = 0;
        Set(ChangeState.NoChanges);
        return Task.CompletedTask;
    }

    // Saving has no backing store yet: it clears the pending state exactly as undoing does.
    public Task SaveAsync(CancellationToken cancellationToken = default) => UndoAsync(cancellationToken);

    private void Set(ChangeState state)
    {
        State = state;
        Changed?.Invoke();
    }
}