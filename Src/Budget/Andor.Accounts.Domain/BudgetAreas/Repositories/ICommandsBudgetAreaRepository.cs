using Andor.Accounts.Domain.Accounts.ValueObjects;

namespace Andor.Accounts.Domain.BudgetAreas.Repositories;

public interface ICommandsBudgetAreaRepository
{
    /// <summary>The stored areas with their links; null when the account uses the default areas.</summary>
    Task<BudgetAreaPlan?> GetAsync(AccountId accountId, CancellationToken cancellationToken);

    /// <summary>Replaces every area and link of the account in one save; null removes them (back to the defaults).</summary>
    Task ReplaceAsync(AccountId accountId, BudgetAreaPlan? plan, CancellationToken cancellationToken);
}
