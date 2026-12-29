namespace Andor.Accounts.Application.Planning;

/// <summary>The services that hold what is planned for an account.</summary>
public enum PlanningModule
{
    Tasks,
    Assets,
    Goals,
}

public enum PlanningCallStatus
{
    Ok,

    /// <summary>The service answered with the reasons (<see cref="PlanningAnswer{T}.Errors"/>).</summary>
    Refused,
    NoAccess,
    NotFound,

    /// <summary>No answer that says what happened: a change may have been saved or not.</summary>
    Unavailable,
}

public sealed record PlanningAnswer<T>(PlanningCallStatus Status, T? Data, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public static PlanningAnswer<T> Of(PlanningCallStatus status) => new(status, default, [], []);
}

/// <summary>
/// Calls Tasks, Assets and Goals about one account with the token of the current request, so each service applies its own
/// rules and what the person may do. Used by the MCP tools; a change is sent once, never repeated.
/// </summary>
public interface IPlanningModules
{
    /// <param name="path">What comes after <c>v1/account/{accountId}/</c>.</param>
    Task<PlanningAnswer<T>> GetAsync<T>(PlanningModule module, Guid accountId, string path, CancellationToken cancellationToken);

    /// <param name="path">What comes after <c>v1/account/{accountId}/</c>.</param>
    Task<PlanningAnswer<T>> PostAsync<T>(PlanningModule module, Guid accountId, string path, object? body, CancellationToken cancellationToken);
}
