namespace Andor.Accounts.Application;

public enum DeactivationOutcome
{
    Done,

    /// <summary>Their plan pays a budget that other people use.</summary>
    PaysForOthers,

    /// <summary>Identity did not accept it (an administrator, or it could not be reached).</summary>
    Refused,
}

public interface ISharedBudgets
{
    /// <summary>Whether a budget with other members runs on this person's plan.</summary>
    Task<bool> PaysForOthersAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Turns the person's sign-in off in Identity, with their own token.</summary>
public interface IIdentityDeactivation
{
    Task<bool> DeactivateAsync(string bearerToken, CancellationToken cancellationToken);
}

public sealed class OwnUserDeactivation(ISharedBudgets budgets, IIdentityDeactivation identity)
{
    public async Task<DeactivationOutcome> DeactivateAsync(Guid userId, string bearerToken, CancellationToken cancellationToken)
    {
        if (await budgets.PaysForOthersAsync(userId, cancellationToken))
        {
            return DeactivationOutcome.PaysForOthers;
        }

        return await identity.DeactivateAsync(bearerToken, cancellationToken)
            ? DeactivationOutcome.Done
            : DeactivationOutcome.Refused;
    }
}
