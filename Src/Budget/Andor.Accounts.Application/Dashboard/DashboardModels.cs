using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Application.Dashboard;

/// <summary>Reads of the dashboard (spec dashboard §2.1). Movements come fully loaded (subcategory, lines, payment method).</summary>
public interface IDashboardQueries
{
    /// <summary>Not deleted, with <c>from ≤ date &lt; to</c>.</summary>
    Task<List<FinancialMovement>> BetweenAsync(Guid accountId, DateTime from, DateTime to, CancellationToken cancellationToken);

    /// <summary>
    /// Balance effect of everything realized before <paramref name="before"/>: income − expenses that leave the account
    /// (not card purchases) − invoice payments.
    /// </summary>
    Task<decimal> BalanceBeforeAsync(Guid accountId, DateTime before, CancellationToken cancellationToken);

    /// <summary>Invoice payments (any date, not deleted) for invoices from <paramref name="fromIndex"/> to <paramref name="toIndex"/> (year*12+month-1).</summary>
    Task<List<FinancialMovement>> InvoicePaymentsAsync(Guid accountId, int fromIndex, int toIndex, CancellationToken cancellationToken);

    /// <summary>Card purchases of these invoices, whatever their date (not deleted).</summary>
    Task<List<FinancialMovement>> InvoicePurchasesAsync(Guid accountId, IReadOnlyCollection<Guid> cardIds, int fromIndex, int toIndex,
        CancellationToken cancellationToken);

    Task<List<FinancialMovement>> RecentAsync(Guid accountId, int take, CancellationToken cancellationToken);

    Task<List<CardInvoiceStatement>> StatementsAsync(Guid accountId, int fromIndex, int toIndex, CancellationToken cancellationToken);

    Task<CardInvoiceStatement?> StatementAsync(Guid accountId, Guid cardId, int year, int month, CancellationToken cancellationToken);

    void AddStatement(CardInvoiceStatement statement);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Month index used to compare invoices: <c>year * 12 + (month − 1)</c>.</summary>
public static class MonthIndex
{
    public static int Of(int year, int month) => (year * 12) + (month - 1);

    public static (int Year, int Month) From(int index) => (index / 12, (index % 12) + 1);
}

/// <summary>
/// Weeks of a month for "Gastos por Semana": Monday to Sunday, cut at the month edges (week 1 runs from day 1 to the
/// first Sunday; the last week ends on the last day).
/// </summary>
public static class MonthWeeks
{
    public static IReadOnlyList<(DateOnly From, DateOnly To)> Of(int year, int month)
    {
        var weeks = new List<(DateOnly, DateOnly)>();
        var day = new DateOnly(year, month, 1);
        var last = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        while (day <= last)
        {
            var toSunday = ((int)DayOfWeek.Sunday - (int)day.DayOfWeek + 7) % 7;
            var end = day.AddDays(toSunday);
            if (end > last)
            {
                end = last;
            }

            weeks.Add((day, end));
            day = end.AddDays(1);
        }

        return weeks;
    }
}
