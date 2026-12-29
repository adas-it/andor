using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Application.Dashboard;

/// <summary>
/// Reads of the dashboard (spec dashboard §2.1). The blocks computed in memory read <see cref="DashboardMovement"/>, a flat
/// projection with only what they use; <see cref="RecentAsync"/> keeps the full movement for the movement output.
/// </summary>
public interface IDashboardQueries
{
    /// <summary>
    /// Not deleted, dated in either window (<c>from ≤ date &lt; to</c>; the windows may overlap), each movement once, ordered
    /// by id.
    /// </summary>
    Task<List<DashboardMovement>> BetweenAsync(Guid accountId, DateWindow first, DateWindow second, CancellationToken cancellationToken);

    /// <summary>
    /// Balance effect of everything realized before <paramref name="before"/>: income − expenses that leave the account
    /// (not card purchases) − invoice payments.
    /// </summary>
    Task<decimal> BalanceBeforeAsync(Guid accountId, DateTime before, CancellationToken cancellationToken);

    /// <summary>
    /// The realized invoice payments (any date, not deleted) of the invoices of these cards from <paramref name="fromIndex"/>
    /// to <paramref name="toIndex"/> (<see cref="MonthIndex"/>), ordered by date then id. An invoice can have several (partial payments).
    /// </summary>
    Task<List<DashboardInvoicePayment>> InvoicePaymentsAsync(Guid accountId, IReadOnlyCollection<Guid> cardIds, int fromIndex, int toIndex,
        CancellationToken cancellationToken);

    /// <summary>
    /// Every invoice of a card with something realized in it, paid to it or stated by the bank, whatever its month, oldest
    /// first; empty when nothing was ever paid to the card (there is no credit to carry).
    /// </summary>
    Task<List<InvoiceCredit.Month>> InvoiceMonthsAsync(Guid accountId, Guid cardId, CancellationToken cancellationToken);

    /// <summary>Card purchases of these invoices, whatever their date (not deleted), ordered by date then id.</summary>
    Task<List<DashboardMovement>> InvoicePurchasesAsync(Guid accountId, IReadOnlyCollection<Guid> cardIds, int fromIndex, int toIndex,
        CancellationToken cancellationToken);

    Task<List<FinancialMovement>> RecentAsync(Guid accountId, int take, CancellationToken cancellationToken);

    Task<List<CardInvoiceStatement>> StatementsAsync(Guid accountId, int fromIndex, int toIndex, CancellationToken cancellationToken);

    Task<CardInvoiceStatement?> StatementAsync(Guid accountId, Guid cardId, int year, int month, CancellationToken cancellationToken);

    /// <summary>Net investment transfers (InvestmentDeposit - InvestmentWithdrawal) realized in <paramref name="year"/> excluding <paramref name="lockedMonths"/>.</summary>
    Task<decimal> NetInvestmentTransfersAsync(Guid accountId, int year, IReadOnlyCollection<int> lockedMonths, CancellationToken cancellationToken);

    void AddStatement(CardInvoiceStatement statement);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Dates with <c>From ≤ date &lt; To</c>.</summary>
public sealed record DateWindow(DateTime From, DateTime To);

/// <summary>An invoice of a card.</summary>
public sealed record DashboardInvoice(Guid CardId, int Year, int Month);

/// <summary>A realized payment of an invoice.</summary>
public sealed record DashboardInvoicePayment(Guid CardId, int Year, int Month, Guid MovementId, DateTime Date, string Name, decimal Value);

/// <summary>The category of a subcategory, as the dashboard shows it.</summary>
public sealed record DashboardCategory(string? Name, string? Avatar, string? Color);

/// <summary>
/// A subcategory as the dashboard reads it. <see cref="Category"/> is null when the category is soft deleted (the
/// subcategory is null itself when it is soft deleted).
/// </summary>
public sealed record DashboardSubCategory(Guid Id, string? Name, Guid CategoryId, DashboardCategory? Category);

/// <summary>A line of a split movement. Lines whose subcategory or category is soft deleted are not read.</summary>
public sealed record DashboardMovementLine(DashboardSubCategory SubCategory, decimal Value);

/// <summary>
/// The fields of a movement the dashboard computes with: the same values the full <see cref="FinancialMovement"/> would
/// give, without its other columns. Movements whose payment method is soft deleted are not read, as with the full entity.
/// </summary>
public sealed record DashboardMovement(
    Guid Id,
    DateTime Date,
    string Name,
    decimal Value,
    MovementType Type,
    MovementStatus Status,
    Guid PaymentMethodId,
    PaymentMethodKind PaymentMethodKind,
    string? PaymentMethodName,
    DashboardSubCategory? SubCategory,
    int? InvoiceYear,
    int? InvoiceMonth,
    IReadOnlyList<DashboardMovementLine> Lines)
{
    /// <inheritdoc cref="FinancialMovement.IsCreditPurchase"/>
    public bool IsCreditPurchase => PaymentMethodKind == PaymentMethodKind.Credit && Type != MovementType.Transfer;

    /// <inheritdoc cref="FinancialMovement.IsInvoicePayment"/>
    public bool IsInvoicePayment => PaymentMethodKind == PaymentMethodKind.InvoicePayment;

    /// <inheritdoc cref="FinancialMovement.IsSplit"/>
    public bool IsSplit => Lines.Count > 0;

    /// <inheritdoc cref="FinancialMovement.IsCashbackCredit"/>
    public bool IsCashbackCredit { get; init; }

    /// <inheritdoc cref="FinancialMovement.OffsetsExpense"/>
    public bool OffsetsExpense { get; init; }

    public TransferKind? TransferKind { get; init; }

    public MovementType ResultType => IsCashbackCredit || OffsetsExpense ? MovementType.MoneySpending : Type;

    /// <inheritdoc cref="FinancialMovement.PrincipalValue"/>
    public decimal? PrincipalValue { get; init; }

    public decimal ResultValue => IsCashbackCredit || OffsetsExpense ? -Value : Value - (PrincipalValue ?? 0);

    /// <inheritdoc cref="FinancialMovement.CountsInResult"/>
    public bool CountsInResult => MovementResult.Counts(Type, PaymentMethodKind);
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
