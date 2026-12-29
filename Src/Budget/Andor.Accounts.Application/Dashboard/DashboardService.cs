using System.Globalization;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Dashboard;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Dashboard;

public interface IDashboardService
{
    Task<ApplicationResult<DashboardOutput?>> GetAsync(AccountId accountId, int year, int month, int upcomingDays,
        CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> SetStatementAsync(AccountId accountId, Guid cardId, int year, int month, decimal amount,
        CancellationToken cancellationToken);
}

/// <summary>
/// The dashboard in one call (spec dashboard §1). Balance is cash basis (card purchases leave the account only through
/// invoice payments); spending and categories are by date of purchase, realized only. An invoice counts as paid only
/// when a realized invoice payment exists for it.
/// </summary>
public sealed class DashboardService(
    IAccountQueriesRepository accounts,
    IDashboardQueries queries,
    IBudgetVsActualService budget,
    IHistoryWindowService history,
    IMemberPermissions permissions,
    IMovementOutputBuilder builder,
    IMovementAttachmentsReader attachments,
    ICurrentUserService currentUser) : IDashboardService
{
    private const string Iso = "yyyy-MM-dd";

    private static string Day(DateOnly date) => date.ToString(Iso, CultureInfo.InvariantCulture);

    private static bool IsRealized(DashboardMovement m) => m.Status == MovementStatus.Accomplished;

    private static bool IsExpense(DashboardMovement m) => m.Type == MovementType.MoneySpending;

    private sealed record Card(Guid Id, string Name, string? Color, int ClosingDay, int DueDay);

    public async Task<ApplicationResult<DashboardOutput?>> GetAsync(AccountId accountId, int year, int month, int upcomingDays,
        CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<DashboardOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var currency = account.Currency?.Iso;
        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        if (window.IsLocked(year, month))
        {
            return ApplicationResult<DashboardOutput?>.Success(Data: new DashboardOutput(currency, true) { LockedMonths = [month] });
        }

        upcomingDays = UpcomingWindow(upcomingDays);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var upcomingEnd = today.AddDays(upcomingDays);

        // the forecast of a month ahead adds up everything from the current month to it
        var currentMonthStart = new DateOnly(today.Year, today.Month, 1);
        var forecastStart = Earlier(monthStart, currentMonthStart);

        // the movements from there to the selected month and of the upcoming window (card invoices are read by invoice below)
        var loaded = await queries.BetweenAsync(account.Id.Value, new DateWindow(At(forecastStart), At(monthEnd.AddDays(1))),
            new DateWindow(At(today), At(upcomingEnd.AddDays(1))), cancellationToken);
        var inMonth = loaded.Where(m => DateOnly.FromDateTime(m.Date) >= monthStart && DateOnly.FromDateTime(m.Date) <= monthEnd).ToList();

        var cards = account.PaymentMethods
            .Where(x => x.IsActive && x.PaymentMethod is { Kind: PaymentMethodKind.Credit, ClosingDay: not null, DueDay: not null })
            .Select(x => new Card(x.PaymentMethodId.Value, x.EffectiveName, x.RequiredPaymentMethod.Color, x.RequiredPaymentMethod.ClosingDay!.Value,
                x.RequiredPaymentMethod.DueDay!.Value))
            .ToList();

        var invoices = await InvoicesAsync(account, cards, year, month, today, cancellationToken);

        // the balance of the period: at the end of a month that is over, up to today otherwise
        var closed = monthEnd < today;
        var current = account.OpeningBalance
            + await queries.BalanceBeforeAsync(account.Id.Value, At((closed ? monthEnd : today).AddDays(1)), cancellationToken);
        var dueInMonth = DueBetween(invoices, monthStart, monthEnd);
        var plannedOut = PlannedOut(inMonth);
        var untilMonthEnd = loaded.Where(m => DateOnly.FromDateTime(m.Date) >= forecastStart && DateOnly.FromDateTime(m.Date) <= monthEnd).ToList();
        var dueUntilMonthEnd = DueBetween(invoices, forecastStart, monthEnd);

        // spending
        var realizedExpenses = inMonth.Where(m => IsRealized(m) && m.ResultType == MovementType.MoneySpending && m.CountsInResult).ToList();
        // "Saídas da conta" (spec dashboard §1): expenses that leave the balance, invoice payments included by design; a
        // transfer is not an expense (a cash advance enters the balance) and stays out with the type
        var outflows = inMonth.Where(m => IsRealized(m) && IsExpense(m) && !m.IsCreditPurchase).Sum(m => m.Value);
        var plannedExpenses = inMonth.Where(m => !IsRealized(m) && m.ResultType == MovementType.MoneySpending && m.CountsInResult)
            .Sum(m => m.ResultValue);
        var realizedIncome = inMonth.Where(m => IsRealized(m) && m.Type == MovementType.MoneyDeposit && !m.IsCreditPurchase).Sum(m => m.Value);

        var aheadFrom = Later(monthStart, today);
        var plannedIncomeAhead = inMonth
            .Where(m => !IsRealized(m) && m.Type == MovementType.MoneyDeposit && !m.IsCreditPurchase && DateOnly.FromDateTime(m.Date) >= aheadFrom)
            .Sum(m => m.Value);
        var previousMonthBalance = account.OpeningBalance
            + await queries.BalanceBeforeAsync(account.Id.Value, At(monthStart), cancellationToken);

        var output = new DashboardOutput(currency, false)
        {
            Balance = Forecast(current, invoices, dueUntilMonthEnd, monthEnd, PendingOut(untilMonthEnd, today), PendingIn(untilMonthEnd, today), closed) with
            {
                Series = BalanceSeries(previousMonthBalance, current, inMonth, untilMonthEnd, dueUntilMonthEnd, monthStart, monthEnd, today, closed),
            },
            Spending = new DashboardSpendingOutput(realizedExpenses.Sum(m => m.ResultValue), realizedExpenses.Where(m => m.IsCreditPurchase).Sum(m => m.ResultValue),
                outflows, plannedExpenses),
            Kpis = new DashboardKpisOutput(plannedOut + dueInMonth.Sum(i => i.Remaining), plannedIncomeAhead, previousMonthBalance,
                realizedIncome - outflows),
            Weekly = Weekly(inMonth, year, month),
            ByCategory = ByCategory(realizedExpenses),
            Budget = await permissions.HasAsync(account.Id.Value, currentUser.GetCurrentUser().UserId, AccountPermissions.Budgets.View,
                cancellationToken)
                ? await BudgetAsync(account, year, month, cancellationToken)
                : null,
            Upcoming = Upcoming(loaded, invoices, today, upcomingEnd),
            Cards = cards.Select(c => CardOutput(c, invoices.Where(i => i.Card.Id == c.Id && i.Shown).ToList())).ToList(),
            OpenCardsTotal = invoices.Where(i => i.Shown).Sum(i => i.Remaining),
            Recent = await RecentAsync(account, cancellationToken),
        };

        return ApplicationResult<DashboardOutput?>.Success(Data: output);
    }

    private static DateTime At(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    // ==============================|| INVOICES ||============================== //

    private sealed record InvoiceState(
        Card Card,
        int Year,
        int Month,
        DateOnly Closing,
        DateOnly Due,
        decimal Total,
        decimal? StatementAmount,
        List<DashboardMovement> Purchases,
        List<DashboardInvoicePayment> Payments,
        decimal CarriedCredit,
        bool Shown)
    {
        /// <summary>Every payment made to the invoice, added up: none of them settles it by itself.</summary>
        public decimal PaidAmount => Payments.Sum(p => p.Value);

        public decimal Remaining => Math.Max(Total - PaidAmount - CarriedCredit, 0);

        /// <summary>What goes on to the next invoice.</summary>
        public decimal Excess => InvoiceCredit.ExcessOf(new InvoiceCredit.Month(Year, Month, Total, StatementAmount, PaidAmount), CarriedCredit);

        public bool Paid => Remaining == 0 && (Payments.Count > 0 || (CarriedCredit > 0 && Total > 0));

        public string Status(DateOnly today)
        {
            if (Paid)
            {
                return "paid";
            }

            return Closing < today ? "closed_unpaid" : "accumulating";
        }
    }

    /// <summary>
    /// For each card: the invoice due in the selected month and the next one (shown in the cards block), plus the
    /// invoices due in the following months (forecast notes) and in the upcoming window.
    /// </summary>
    private async Task<List<InvoiceState>> InvoicesAsync(Account account, List<Card> cards, int year, int month, DateOnly today,
        CancellationToken cancellationToken)
    {
        if (cards.Count == 0)
        {
            return [];
        }

        var selected = MonthIndex.Of(year, month);
        var fromIndex = Math.Min(selected, MonthIndex.Of(today.Year, today.Month)) - 2;
        var toIndex = Math.Max(selected, MonthIndex.Of(today.Year, today.Month)) + 3;
        var purchases = await queries.InvoicePurchasesAsync(account.Id.Value, cards.Select(c => c.Id).ToList(), fromIndex, toIndex, cancellationToken);
        var payments = await queries.InvoicePaymentsAsync(account.Id.Value, cards.Select(c => c.Id).ToList(), fromIndex, toIndex, cancellationToken);
        var statements = await queries.StatementsAsync(account.Id.Value, fromIndex, toIndex, cancellationToken);

        var result = new List<InvoiceState>();
        foreach (var card in cards)
        {
            // the credit comes from any earlier invoice, also the ones before the window
            var history = await queries.InvoiceMonthsAsync(account.Id.Value, card.Id, cancellationToken);

            // the invoice due in the selected month: its own month when the due day comes after the closing day
            var anchor = card.DueDay > card.ClosingDay ? selected : selected - 1;
            for (var index = fromIndex; index <= toIndex; index++)
            {
                var (y, m) = MonthIndex.From(index);
                var own = purchases.Where(p => p.PaymentMethodId == card.Id && p.InvoiceYear == y && p.InvoiceMonth == m).ToList();
                result.Add(new InvoiceState(card, y, m, InvoicePeriod.ClosingDate(y, m, card.ClosingDay),
                    InvoicePeriod.DueDate(y, m, card.ClosingDay, card.DueDay),
                    own.Where(IsRealized).Sum(p => p.Type == MovementType.MoneyDeposit ? -p.Value : p.Value),
                    statements.FirstOrDefault(s => s.CardId == card.Id && s.Year == y && s.Month == m)?.Amount,
                    own, payments.Where(p => p.CardId == card.Id && p.Year == y && p.Month == m).ToList(), InvoiceCredit.Before(history, y, m),
                    index == anchor || index == anchor + 1));
            }
        }

        return result;
    }

    private static DashboardCardOutput CardOutput(Card card, List<InvoiceState> shown)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return new DashboardCardOutput(card.Id.ToString(), card.Name, card.Color, card.DueDay, card.ClosingDay,
            shown.OrderBy(i => MonthIndex.Of(i.Year, i.Month))
                .Select(i => new DashboardInvoiceOutput(i.Year, i.Month, i.Status(today), i.Total, Day(i.Due), Day(i.Closing), i.StatementAmount,
                    i.Purchases.Where(IsRealized).OrderByDescending(p => p.Date)
                        .Select(p => new DashboardPurchaseOutput(p.Id.ToString(), Day(DateOnly.FromDateTime(p.Date)), p.Name,
                            p.SubCategory?.Category?.Name ?? p.Lines.FirstOrDefault()?.SubCategory.Category?.Name,
                            p.Type == MovementType.MoneyDeposit ? -p.Value : p.Value)
                        {
                            Kind = p.Type == MovementType.Transfer ? "cash_advance" : p.Type == MovementType.MoneyDeposit ? "credit" : null,
                        })
                        .ToList())
                {
                    PaidAmount = i.PaidAmount,
                    Remaining = i.Remaining,
                    CarriedCredit = i.CarriedCredit,
                    Excess = i.Excess,
                    Payments = i.Payments.Select(p => new DashboardInvoicePaymentOutput(p.MovementId.ToString(), Day(DateOnly.FromDateTime(p.Date)), p.Name, p.Value))
                        .ToList(),
                })
                .ToList());
    }

    private static int UpcomingWindow(int days) => days is 7 or 15 or 30 ? days : 15;

    private static DateOnly Earlier(DateOnly a, DateOnly b) => a < b ? a : b;

    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;

    /// <summary>The unpaid invoices with something to pay that are due in the range, by due date.</summary>
    private static List<InvoiceState> DueBetween(List<InvoiceState> invoices, DateOnly from, DateOnly to)
        => invoices.Where(i => i.Due >= from && i.Due <= to && i.Remaining > 0).OrderBy(i => i.Due).ToList();

    /// <summary>Planned expenses that will leave the balance: card purchases leave through their invoice.</summary>
    private static decimal PlannedOut(List<DashboardMovement> movements)
        => movements.Where(m => !IsRealized(m) && IsExpense(m) && !m.IsCreditPurchase && m.CountsInResult).Sum(m => m.Value);

    private static decimal PlannedIn(List<DashboardMovement> movements)
        => movements.Where(m => !IsRealized(m) && m.Type == MovementType.MoneyDeposit && !m.IsCreditPurchase).Sum(m => m.Value);

    /// <summary>Not in the balance yet: planned, or realized on a day after today (the balance only counts up to today).</summary>
    private static bool NotInBalance(DashboardMovement m, DateOnly today) => !IsRealized(m) || DateOnly.FromDateTime(m.Date) > today;

    /// <summary>What still has to leave the balance: the planned expenses and the realized ones dated after today.</summary>
    private static decimal PendingOut(List<DashboardMovement> movements, DateOnly today)
        => movements.Where(m => NotInBalance(m, today) && IsExpense(m) && !m.IsCreditPurchase && m.CountsInResult).Sum(m => m.Value);

    /// <summary>What still has to enter the balance: the planned income and the realized one dated after today.</summary>
    private static decimal PendingIn(List<DashboardMovement> movements, DateOnly today)
        => movements.Where(m => NotInBalance(m, today) && m.Type == MovementType.MoneyDeposit && !m.IsCreditPurchase).Sum(m => m.Value);

    private static DashboardBalanceOutput Forecast(decimal current, List<InvoiceState> invoices, List<InvoiceState> due,
        DateOnly monthEnd, decimal plannedOut, decimal plannedIn, bool closed)
    {
        // "it only enters the forecast of month X" says nothing about a month that is over
        var notes = invoices
            .Where(i => !closed && i.Due > monthEnd && i.Remaining > 0)
            .GroupBy(i => i.Card.Id)
            .Select(g => g.OrderBy(i => i.Due).First())
            .Select(i => new DashboardForecastNoteOutput(i.Card.Id.ToString(), i.Card.Name, i.Remaining, i.Due.Month, i.Due.Year))
            .ToList();
        var bills = due.Select(i => new DashboardForecastInvoiceOutput(i.Card.Id.ToString(), i.Card.Name, Day(i.Due), i.Remaining)).ToList();

        return new DashboardBalanceOutput(current, current - due.Sum(i => i.Remaining) - plannedOut + plannedIn,
            new DashboardForecastBreakdownOutput(bills, plannedOut, plannedIn, notes))
        { Closed = closed };
    }

    /// <summary>
    /// The balance at the end of each day: realized up to today (the month's opening balance plus what left or entered the
    /// account), then projected with the same planned movements and invoices by due date the forecast adds up, so the last
    /// point is the forecast. What is planned for a day that has passed (overdue) lands on the first projected day.
    /// </summary>
    private static List<DashboardBalancePointOutput> BalanceSeries(decimal opening, decimal current, List<DashboardMovement> inMonth,
        List<DashboardMovement> untilMonthEnd, List<InvoiceState> due, DateOnly monthStart, DateOnly monthEnd, DateOnly today, bool closed)
    {
        var points = new List<DashboardBalancePointOutput>();

        if (monthStart <= today)
        {
            var lastActual = Earlier(today, monthEnd);
            var running = opening;
            var byDay = inMonth
                .Where(m => IsRealized(m) && !m.IsCreditPurchase)
                .GroupBy(m => DateOnly.FromDateTime(m.Date))
                .ToDictionary(g => g.Key,
                    g => g.Sum(m => TransferKindExtensions.SignedBalanceDelta(m.Type, m.TransferKind, m.Value)));
            for (var day = monthStart; day <= lastActual; day = day.AddDays(1))
            {
                running += byDay.GetValueOrDefault(day);
                points.Add(new DashboardBalancePointOutput(Day(day), running, false));
            }
        }

        if (closed)
        {
            return points;
        }

        var firstProjected = today.AddDays(1);
        var effects = new Dictionary<DateOnly, decimal>();

        void Add(DateOnly date, decimal amount)
        {
            var day = Later(date, firstProjected);
            effects[day] = effects.GetValueOrDefault(day) + amount;
        }

        foreach (var m in untilMonthEnd.Where(m => NotInBalance(m, today)))
        {
            var date = DateOnly.FromDateTime(m.Date);
            if (m.Type == MovementType.MoneyDeposit && !m.IsCreditPurchase)
            {
                Add(date, m.Value);
            }
            else if (IsExpense(m) && !m.IsCreditPurchase && m.CountsInResult)
            {
                Add(date, -m.Value);
            }
        }

        foreach (var invoice in due)
        {
            Add(invoice.Due, -invoice.Remaining);
        }

        // a month ahead starts from what the days before it add to the balance
        var projected = current;
        for (var day = firstProjected; day < monthStart; day = day.AddDays(1))
        {
            projected += effects.GetValueOrDefault(day);
        }

        for (var day = Later(firstProjected, monthStart); day <= monthEnd; day = day.AddDays(1))
        {
            projected += effects.GetValueOrDefault(day);
            points.Add(new DashboardBalancePointOutput(Day(day), projected, true));
        }

        return points;
    }

    // ==============================|| UPCOMING ||============================== //

    private static List<DashboardUpcomingOutput> Upcoming(List<DashboardMovement> loaded, List<InvoiceState> invoices, DateOnly today,
        DateOnly end)
    {
        var movements = loaded
            .Where(m => !IsRealized(m) && IsExpense(m) && !m.IsCreditPurchase && m.CountsInResult)
            .Where(m => DateOnly.FromDateTime(m.Date) >= today && DateOnly.FromDateTime(m.Date) <= end)
            .Select(m => new DashboardUpcomingOutput("movement", m.Id.ToString(), Day(DateOnly.FromDateTime(m.Date)), m.Name,
                m.SubCategory?.Name ?? m.PaymentMethodName, m.Value, false));
        var cards = invoices
            .Where(i => i.Remaining > 0 && i.Due >= today && i.Due <= end)
            .Select(i => new DashboardUpcomingOutput("invoice", i.Card.Id.ToString(), Day(i.Due), i.Card.Name, null, i.Remaining, false)
            {
                Invoice = new MovementInvoiceOutput(i.Card.Id.ToString(), i.Year, i.Month),
                Color = i.Card.Color,
            });
        return movements.Concat(cards).OrderBy(u => u.Date).ThenBy(u => u.Name).ToList();
    }

    // ==============================|| WEEKLY / CATEGORIES ||============================== //

    private static IEnumerable<(DashboardSubCategory Sub, decimal Value)> Parts(DashboardMovement m)
    {
        if (m.IsSplit)
        {
            return m.Lines.Select(l => (l.SubCategory, l.Value));
        }

        if (m.SubCategory is null)
        {
            return [];
        }

        return [(m.SubCategory, m.ResultValue)];
    }

    /// <summary>The parts of a movement whose subcategory still has its category.</summary>
    private static IEnumerable<(DashboardMovement Movement, Guid CategoryId, DashboardCategory Category, decimal Value)> CategoryParts(
        DashboardMovement m)
    {
        foreach (var (sub, value) in Parts(m))
        {
            if (sub.Category is { } category)
            {
                yield return (m, sub.CategoryId, category, value);
            }
        }
    }

    private static DashboardWeeklyOutput Weekly(List<DashboardMovement> inMonth, int year, int month)
    {
        var weeks = MonthWeeks.Of(year, month);
        var rows = inMonth
            .Where(m => IsRealized(m) && m.CountsInResult)
            .SelectMany(m => Parts(m).Select(p => (Movement: m, p.Sub, p.Value)))
            .GroupBy(x => x.Sub.Id)
            .Select(g =>
            {
                var sub = g.First().Sub;
                var cells = weeks.Select(w =>
                {
                    var items = g.Where(x => DateOnly.FromDateTime(x.Movement.Date) >= w.From && DateOnly.FromDateTime(x.Movement.Date) <= w.To).ToList();
                    return new DashboardWeeklyCellOutput(items.Sum(x => x.Value), items.Where(x => x.Movement.IsCreditPurchase).Sum(x => x.Value),
                        items.Where(x => x.Movement.IsCreditPurchase).Select(x => x.Movement.PaymentMethodId.ToString()).Distinct().ToList());
                }).ToList();
                return new DashboardWeeklyRowOutput(sub.Id.ToString(), sub.Name ?? string.Empty, sub.Category?.Name ?? string.Empty,
                    sub.Category?.Avatar, sub.Category?.Color, g.First().Movement.ResultType == MovementType.MoneyDeposit ? "income" : "expense", cells);
            })
            .OrderBy(r => r.Type == "income" ? 0 : 1).ThenByDescending(r => r.Cells.Sum(c => c.Amount))
            .ToList();
        return new DashboardWeeklyOutput(
            weeks.Select((w, i) => new DashboardWeekOutput((i + 1).ToString(CultureInfo.InvariantCulture), Day(w.From), Day(w.To))).ToList(),
            rows);
    }

    private static List<DashboardCategoryOutput> ByCategory(List<DashboardMovement> realizedExpenses)
        => realizedExpenses
            .SelectMany(CategoryParts)
            .GroupBy(x => x.CategoryId)
            .Select(g =>
            {
                var category = g.First().Category;
                return new DashboardCategoryOutput(g.Key.ToString(), category.Name ?? string.Empty, category.Avatar, category.Color, g.Sum(x => x.Value),
                    g.Where(x => x.Movement.IsCreditPurchase).Sum(x => x.Value));
            })
            .OrderByDescending(c => c.Total)
            .ToList();

    // ==============================|| BUDGET / RECENT ||============================== //

    private async Task<DashboardBudgetOutput> BudgetAsync(Account account, int year, int month, CancellationToken cancellationToken)
    {
        var computed = await budget.YearAsync(account, year, cancellationToken);
        var index = month - 1;
        var categories = (computed?.Lines ?? [])
            .Where(l => !l.IsIncome)
            .GroupBy(l => l.CategoryId)
            .Select(g => new DashboardBudgetCategoryOutput(
                g.Key.ToString(),
                g.First().CategoryName,
                g.First().Icon,
                g.First().Color,
                g.Sum(l => l.Planned[index]),
                g.Sum(l => l.Actual[index] ?? 0),
                g.Sum(l => l.FromSaved[index] ?? 0)))
            .ToList();

        return new DashboardBudgetOutput(
            categories.Sum(c => c.Planned),
            categories.Sum(c => c.Actual),
            categories.Count(c => BudgetRules.IsOver(c.Planned, c.Actual, c.FromSaved)),
            categories.Where(c => c.Planned > 0 || c.Actual > 0)
                .OrderByDescending(c => BudgetRules.UsageRatio(c.Planned, c.Actual, c.FromSaved))
                .Take(5)
                .ToList(),
            categories.Sum(c => c.FromSaved))
        {
            HasBudget = computed?.HasBudget ?? false,
        };
    }

    private async Task<List<FinancialMovementOutput>> RecentAsync(Account account, CancellationToken cancellationToken)
    {
        var recent = await queries.RecentAsync(account.Id.Value, 5, cancellationToken);
        var files = await attachments.ListAsync(recent.Select(x => x.Id.Value).ToList(), cancellationToken);
        return await builder.BuildAsync(account, recent, files, cancellationToken);
    }

    // ==============================|| STATEMENT ||============================== //

    public async Task<ApplicationResult<object?>> SetStatementAsync(AccountId accountId, Guid cardId, int year, int month, decimal amount,
        CancellationToken cancellationToken)
    {
        if (!CardInvoiceStatement.IsValidAmount(amount) || month is < 1 or > 12 || year is < 2000 or > 2100)
        {
            return ApplicationResult<object?>.Failure([AccountErrors.InvalidStatementAmount()]);
        }

        var account = await accounts.GetPartialAsync(accountId, AccountParts.PaymentMethods, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<object?>.Failure([AccountErrors.AccountNotFound()]);
        }

        if (!account.PaymentMethods.Any(x => x.PaymentMethodId.Value == cardId && x.PaymentMethod?.Kind == PaymentMethodKind.Credit))
        {
            return ApplicationResult<object?>.Failure([AccountErrors.PaymentMethodNotUsable()]);
        }

        var user = currentUser.GetCurrentUser().UserId;
        var now = DateTime.UtcNow;
        var existing = await queries.StatementAsync(accountId.Value, cardId, year, month, cancellationToken);
        if (existing is null)
        {
            queries.AddStatement(CardInvoiceStatement.New(accountId.Value, cardId, year, month, amount, user, now));
        }
        else
        {
            existing.Change(amount, user, now);
        }

        await queries.SaveChangesAsync(cancellationToken);
        return ApplicationResult<object?>.Success();
    }
}
