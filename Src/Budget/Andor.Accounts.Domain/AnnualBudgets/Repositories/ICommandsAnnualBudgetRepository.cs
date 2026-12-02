using Andor.Accounts.Domain.Accounts.ValueObjects;

namespace Andor.Accounts.Domain.AnnualBudgets.Repositories;

public interface ICommandsAnnualBudgetRepository
{
    /// <summary>The saved budget of the year with its lines; null when nothing was ever saved.</summary>
    Task<AnnualBudget?> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts or updates the budget, replacing its lines. Returns false when another save of the same budget got there
    /// first (the stored version is not the one this instance was loaded with).
    /// </summary>
    Task<bool> PersistAsync(AnnualBudget entity, CancellationToken cancellationToken);
}
