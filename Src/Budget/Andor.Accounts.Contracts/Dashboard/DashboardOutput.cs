using Andor.Accounts.Contracts.FinancialMovements.Response;

namespace Andor.Accounts.Contracts.Dashboard;

/// <summary>
/// <c>GET .../dashboard?year=&amp;month=&amp;upcomingDays=</c> (spec dashboard §2.1). When the month is out of the plan's
/// history only <c>Currency</c> and <c>Locked</c> come back (spec avisos-limite §1d).
/// </summary>
public record DashboardOutput(string? Currency, bool Locked)
{
    public IReadOnlyList<int> LockedMonths { get; init; } = [];
    public DashboardBalanceOutput? Balance { get; init; }
    public DashboardSpendingOutput? Spending { get; init; }
    public DashboardKpisOutput? Kpis { get; init; }
    public DashboardWeeklyOutput? Weekly { get; init; }
    public IReadOnlyList<DashboardCategoryOutput> ByCategory { get; init; } = [];

    /// <summary>Null without <c>Budgets.View</c>.</summary>
    public DashboardBudgetOutput? Budget { get; init; }

    public IReadOnlyList<DashboardUpcomingOutput> Upcoming { get; init; } = [];
    public IReadOnlyList<DashboardCardOutput> Cards { get; init; } = [];
    public decimal OpenCardsTotal { get; init; }

    /// <summary>The 5 latest by creation, in the format of the movement list.</summary>
    public IReadOnlyList<FinancialMovementOutput> Recent { get; init; } = [];
}

/// <summary>
/// <c>Current</c> is the balance of the selected period: up to today, or at the end of the month when it is over.
/// <c>Forecast</c> is <c>Current</c> with what is still unpaid or planned in the month (for a
/// month ahead, from the current month up to it). <c>Closed</c>: the month is over
/// (the card is the closing balance and there are no notes about later invoices).
/// </summary>
public record DashboardBalanceOutput(decimal Current, decimal Forecast, DashboardForecastBreakdownOutput ForecastBreakdown)
{
    public bool Closed { get; init; }

    /// <summary>The balance at the end of each day of the month: realized up to today, projected after (see <see cref="DashboardBalancePointOutput"/>).</summary>
    public IReadOnlyList<DashboardBalancePointOutput> Series { get; init; } = [];
}

/// <summary><c>Date</c> is yyyy-MM-dd. <c>Projected</c>: the point is a forecast (planned movements and invoices by due date), not realized.</summary>
public record DashboardBalancePointOutput(string Date, decimal Balance, bool Projected);

public record DashboardForecastBreakdownOutput(
    IReadOnlyList<DashboardForecastInvoiceOutput> Invoices,
    decimal PlannedExpenses,
    decimal PlannedIncome,
    IReadOnlyList<DashboardForecastNoteOutput> Notes);

public record DashboardForecastInvoiceOutput(string CardId, string Card, string DueDate, decimal Amount);

/// <summary>An invoice due in a later month: "entra só na previsão de {mês}".</summary>
public record DashboardForecastNoteOutput(string CardId, string Card, decimal Amount, int DueMonth, int DueYear);

/// <summary><c>Planned</c>: planned expenses of the month (not in <c>Month</c>, shown as "+ R$ x previstos").</summary>
public record DashboardSpendingOutput(decimal Month, decimal OnCard, decimal AccountOutflows, decimal Planned);

public record DashboardKpisOutput(decimal PlannedExpenses, decimal PlannedIncomeAhead, decimal PreviousMonthBalance, decimal MonthlyResult);

public record DashboardWeeklyOutput(IReadOnlyList<DashboardWeekOutput> Weeks, IReadOnlyList<DashboardWeeklyRowOutput> Rows);

public record DashboardWeekOutput(string Label, string From, string To);

/// <summary><c>Type</c>: income | expense. One cell per week.</summary>
public record DashboardWeeklyRowOutput(
    string SubCategoryId,
    string SubCategory,
    string Category,
    string? Icon,
    string? Color,
    string Type,
    IReadOnlyList<DashboardWeeklyCellOutput> Cells);

/// <summary><c>CardAmount</c>: the part bought on a card (the toggle "Cartão de crédito" removes it).</summary>
public record DashboardWeeklyCellOutput(decimal Amount, decimal CardAmount, IReadOnlyList<string> CardIds);

public record DashboardCategoryOutput(string CategoryId, string Name, string? Icon, string? Color, decimal Total, decimal OnCard);

public record DashboardBudgetOutput(
    decimal Planned,
    decimal Actual,
    int OverCount,
    IReadOnlyList<DashboardBudgetCategoryOutput> Top,
    decimal FromSaved = 0m)
{
    /// <summary>False when the year has no saved budget: "Monte o orçamento do ano".</summary>
    public bool HasBudget { get; init; } = true;
}

public record DashboardBudgetCategoryOutput(
    string CategoryId,
    string Name,
    string? Icon,
    string? Color,
    decimal Planned,
    decimal Actual,
    decimal FromSaved = 0m);

/// <summary><c>Kind</c>: movement | invoice. For an invoice, <c>Id</c> is the card and <c>Invoice</c> its month.</summary>
public record DashboardUpcomingOutput(string Kind, string Id, string Date, string Name, string? Subtitle, decimal Amount, bool Paid)
{
    public MovementInvoiceOutput? Invoice { get; init; }
    public string? Color { get; init; }
}

public record DashboardCardOutput(
    string CardId,
    string Name,
    string? Color,
    int DueDay,
    int ClosingDay,
    IReadOnlyList<DashboardInvoiceOutput> Invoices);

/// <summary><c>Status</c>: closed_unpaid (closed, not paid) | accumulating (between closings) | paid.</summary>
public record DashboardInvoiceOutput(
    int Year,
    int Month,
    string Status,
    decimal Total,
    string DueDate,
    string ClosingDate,
    decimal? StatementAmount,
    IReadOnlyList<DashboardPurchaseOutput> Purchases)
{
    /// <summary>The sum of <see cref="Payments"/>.</summary>
    public decimal PaidAmount { get; init; }

    /// <summary>What is still to pay: <see cref="Total"/> minus <see cref="PaidAmount"/> and <see cref="CarriedCredit"/>, never below zero.</summary>
    public decimal Remaining { get; init; }

    /// <summary>Paid beyond the earlier invoices of the card and not used up yet: it is taken off this one.</summary>
    public decimal CarriedCredit { get; init; }

    /// <summary>What is left over after this invoice and goes on to the next one.</summary>
    public decimal Excess { get; init; }

    /// <summary>The realized payments of the invoice (partial payments make several), by date.</summary>
    public IReadOnlyList<DashboardInvoicePaymentOutput> Payments { get; init; } = [];
}

public record DashboardInvoicePaymentOutput(string MovementId, string Date, string Name, decimal Amount);

public record DashboardPurchaseOutput(string MovementId, string Date, string Name, string? Category, decimal Amount)
{
    /// <summary><c>cash_advance</c> for a card cash advance (no category), <c>credit</c> for a card credit (negative amount); left out for a purchase.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; init; }
}

/// <summary><c>PATCH .../financial-movement/{id}/status</c>: "Marcar paga". <c>Date</c> optional (today when the planned date is future).</summary>
public record ChangeMovementStatusInput(string Status, DateTime? Date);

/// <summary><c>PUT .../payment-method/{cardId}/invoices/{year}/{month}/statement</c>.</summary>
public record InvoiceStatementInput(decimal Amount);
