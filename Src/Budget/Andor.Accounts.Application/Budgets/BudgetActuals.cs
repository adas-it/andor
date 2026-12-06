namespace Andor.Accounts.Application.Budgets;

/// <summary>The realized amount of a subcategory in a month (competence: by the date of the movement).</summary>
public sealed record ActualAmount(Guid SubCategoryId, int Month, decimal Amount);

/// <summary>
/// The "realizado" of the spec Orçado x Realizado §1, shared by <c>vs-actual</c> and the dashboard: not deleted, status
/// realized, by the movement date (a card purchase on its purchase date), split movements by their lines, only what counts
/// in the result (<c>CountsInResult</c>: never an invoice payment nor a transfer).
/// </summary>
public interface IBudgetActualsQueries
{
    Task<IReadOnlyList<ActualAmount>> ByMonthAsync(Guid accountId, int year, CancellationToken cancellationToken);
}

/// <summary>Status of a category or subcategory against its plan (spec Orçado x Realizado §1).</summary>
public enum BudgetStatus
{
    Neutral = 0,
    Within = 1,
    Slightly = 2,
    Over = 3,
}

public static class BudgetRules
{
    /// <summary>Expense: ≤ 100% within, ≤ 110% slightly above, more = over; planned 0 with spending = over.</summary>
    public static BudgetStatus Expense(decimal planned, decimal? actual)
    {
        if (actual is not { } real || real == 0)
        {
            return BudgetStatus.Neutral;
        }

        if (planned <= 0)
        {
            return BudgetStatus.Over;
        }

        var ratio = real / planned;
        if (ratio <= 1m)
        {
            return BudgetStatus.Within;
        }

        return ratio <= 1.1m ? BudgetStatus.Slightly : BudgetStatus.Over;
    }

    /// <summary>"Acima do orçado" for the dashboard count: any status but within/neutral.</summary>
    public static bool IsOver(decimal planned, decimal actual) => Expense(planned, actual) is BudgetStatus.Slightly or BudgetStatus.Over;

    /// <summary>Order of the dashboard top list: real/planned, planned 0 with spending first.</summary>
    public static decimal UsageRatio(decimal planned, decimal actual)
    {
        if (planned <= 0)
        {
            return actual > 0 ? decimal.MaxValue : 0;
        }

        return actual / planned;
    }
}
