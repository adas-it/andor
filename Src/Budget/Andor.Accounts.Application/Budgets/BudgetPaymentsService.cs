using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Budgets;

public sealed record BudgetPaymentMovementLineRow(Guid SubCategoryId, decimal Value);

public sealed record BudgetPaymentMovementRow(
    Guid Id,
    bool IsDeleted,
    DateTime Date,
    DateOnly? RecurrenceDate,
    Guid? RecurrenceId,
    string Name,
    decimal SignedAmount,
    bool IsRealized,
    Guid? SubCategoryId,
    bool CountsInResult,
    IReadOnlyList<BudgetPaymentMovementLineRow> Lines);

public sealed record BudgetPaymentsData(
    IReadOnlyList<BudgetPaymentMovementRow> Movements,
    IReadOnlyList<RecurringMovement> ActiveRecurrences);

public interface IBudgetPaymentsQueries
{
    Task<BudgetPaymentsData> GetDataAsync(Guid accountId, int year, CancellationToken cancellationToken);
}

public interface IBudgetPaymentsService
{
    Task<ApplicationResult<BudgetPaymentsOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken);
}

public sealed class BudgetPaymentsService(
    IAccountQueriesRepository accounts,
    ICommandsAnnualBudgetRepository budgets,
    IBudgetPaymentsQueries queries,
    IHistoryWindowService history,
    TimeProvider timeProvider) : IBudgetPaymentsService
{
    public async Task<ApplicationResult<BudgetPaymentsOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(
            accountId,
            AccountParts.Currency | AccountParts.Categories | AccountParts.SubCategories,
            cancellationToken);
        if (account is null)
        {
            return ApplicationResult<BudgetPaymentsOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        if (!AnnualBudget.IsYearInRange(year, account.StartYear?.Value, today.Year))
        {
            return ApplicationResult<BudgetPaymentsOutput?>.Failure([AccountErrors.BudgetYearOutOfRange()]);
        }

        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        var lockedList = window.LockedMonths(year);
        var locked = lockedList.ToHashSet();

        var firstOpenMonth = year < today.Year ? 13 : year > today.Year ? 1 : today.Month;
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);

        var categoryInfo = account.Categories
            .Where(x => x.Category is not null)
            .ToDictionary(x => x.CategoryId.Value, x => x.Category!);

        var expenseSubCategories = account.SubCategories
            .Where(x => x.SubCategory is not null &&
                        (categoryInfo.GetValueOrDefault(x.SubCategory.CategoryId.Value) ?? x.SubCategory.Category)?.Type == MovementType.MoneySpending)
            .Select(x => x.SubCategoryId.Value)
            .ToHashSet();

        var budget = await budgets.GetAsync(accountId, year, cancellationToken);
        var openingSubs = (budget?.Lines ?? [])
            .Where(l => l.OpeningReserve > 0m && expenseSubCategories.Contains(l.SubCategoryId.Value))
            .Select(l => l.SubCategoryId.Value)
            .ToHashSet();

        var data = await queries.GetDataAsync(accountId.Value, year, cancellationToken);

        var totalsBySub = new Dictionary<Guid, decimal[]>();
        var paymentsBySub = new Dictionary<Guid, List<BudgetPaymentItemOutput>>();
        var seriesBySub = new Dictionary<Guid, List<BudgetPaymentSeriesOutput>>();

        decimal[] TotalsFor(Guid subId)
        {
            if (!totalsBySub.TryGetValue(subId, out var arr))
            {
                arr = new decimal[AnnualBudget.Months];
                totalsBySub[subId] = arr;
            }

            return arr;
        }

        List<BudgetPaymentItemOutput> PaymentsFor(Guid subId)
        {
            if (!paymentsBySub.TryGetValue(subId, out var list))
            {
                list = [];
                paymentsBySub[subId] = list;
            }

            return list;
        }

        List<BudgetPaymentSeriesOutput> SeriesFor(Guid subId)
        {
            if (!seriesBySub.TryGetValue(subId, out var list))
            {
                list = [];
                seriesBySub[subId] = list;
            }

            return list;
        }

        var movementsByRecurrence = data.Movements
            .Where(m => m.RecurrenceId.HasValue)
            .GroupBy(m => m.RecurrenceId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var m in data.Movements)
        {
            if (m.IsDeleted || !m.CountsInResult)
            {
                continue;
            }

            var date = DateOnly.FromDateTime(m.Date);
            if (date.Year != year || locked.Contains(date.Month))
            {
                continue;
            }

            var monthIdx = date.Month - 1;
            var status = m.IsRealized ? "realized" : "planned";
            var dateStr = date.ToString("yyyy-MM-dd");

            if (m.SubCategoryId is { } subId)
            {
                if (!expenseSubCategories.Contains(subId))
                {
                    continue;
                }

                TotalsFor(subId)[monthIdx] += m.SignedAmount;

                if (m.RecurrenceId is { } recId)
                {
                    PaymentsFor(subId).Add(new BudgetPaymentItemOutput(
                        dateStr, m.Name, m.SignedAmount, status, m.Id.ToString(), recId.ToString()));
                }
            }
            else
            {
                foreach (var line in m.Lines)
                {
                    if (!expenseSubCategories.Contains(line.SubCategoryId))
                    {
                        continue;
                    }

                    TotalsFor(line.SubCategoryId)[monthIdx] += line.Value;

                    if (m.RecurrenceId is { } recId)
                    {
                        PaymentsFor(line.SubCategoryId).Add(new BudgetPaymentItemOutput(
                            dateStr, m.Name, line.Value, status, m.Id.ToString(), recId.ToString()));
                    }
                }
            }
        }

        foreach (var r in data.ActiveRecurrences)
        {
            var rule = r.Rule;
            var startDate = r.EffectiveStartDate;
            var datesInYear = rule.DatesUntil(startDate, yearEnd).Where(d => d >= yearStart).ToList();
            if (datesInYear.Count == 0)
            {
                continue;
            }

            var cashbackOffset = r.DiscountKind == DiscountKind.Cashback && r.DiscountValue is > 0m
                ? r.DiscountValue.Value
                : 0m;
            (Guid SubCategoryId, decimal Value)[] targets;
            if (r.SubCategoryId is { } singleSub)
            {
                targets = expenseSubCategories.Contains(singleSub) ? [(singleSub, r.Value - cashbackOffset)] : [];
            }
            else
            {
                var lines = r.Lines;
                var cashbackLineIdx = cashbackOffset > 0m && lines.Count > 0
                    ? lines.Select((l, i) => (l.Value, i)).OrderByDescending(x => x.Value).First().i
                    : -1;
                targets = lines
                    .Select((l, i) => (l.SubCategoryId, Value: i == cashbackLineIdx ? l.Value - cashbackOffset : l.Value))
                    .Where(x => expenseSubCategories.Contains(x.SubCategoryId))
                    .ToArray();
            }

            if (targets.Length == 0)
            {
                continue;
            }

            movementsByRecurrence.TryGetValue(r.Id, out var recMovements);
            recMovements ??= [];

            var occupied = recMovements
                .Select(m => rule.OccurrenceKey(m.RecurrenceDate ?? DateOnly.FromDateTime(m.Date)))
                .ToHashSet();

            var nonDeleted = recMovements.Where(m => !m.IsDeleted).ToList();
            var nextMovementId = nonDeleted
                .Where(m => DateOnly.FromDateTime(m.Date) >= today)
                .OrderBy(m => m.Date).ThenBy(m => m.Id)
                .Select(m => (Guid?)m.Id)
                .FirstOrDefault()
                ?? nonDeleted
                    .OrderByDescending(m => m.Date).ThenBy(m => m.Id)
                    .Select(m => (Guid?)m.Id)
                    .FirstOrDefault();

            var ruleOutput = new BudgetPaymentSeriesRuleOutput(
                StartDate: startDate.ToString("yyyy-MM-dd"),
                Unit: RecurrenceRule.UnitCode(rule.Unit),
                Every: rule.Every,
                Weekdays: rule.Weekdays,
                MonthBy: RecurrenceRule.MonthByCode(rule.MonthBy),
                DayOfMonth: rule.DayOfMonth,
                WeekOrdinal: rule.WeekOrdinal is { } ord ? (int)ord : null,
                EndDate: rule.EndDate?.ToString("yyyy-MM-dd"),
                Count: rule.Count);

            foreach (var (subId, val) in targets)
            {
                var monthly = rule.MonthlyAmount(val, startDate, year);
                SeriesFor(subId).Add(new BudgetPaymentSeriesOutput(
                    RecurrenceId: r.Id.ToString(),
                    Name: r.Name,
                    Value: val,
                    MonthlyAmount: monthly,
                    LongInterval: rule.IsLongInterval,
                    NextMovementId: nextMovementId?.ToString(),
                    Rule: ruleOutput));

                foreach (var d in datesInYear)
                {
                    if (d < today || locked.Contains(d.Month))
                    {
                        continue;
                    }

                    if (occupied.Contains(rule.OccurrenceKey(d)))
                    {
                        continue;
                    }

                    TotalsFor(subId)[d.Month - 1] += val;
                    PaymentsFor(subId).Add(new BudgetPaymentItemOutput(
                        d.ToString("yyyy-MM-dd"), r.Name, val, "projected", null, r.Id.ToString()));
                }
            }
        }

        var includedSubs = paymentsBySub.Keys
            .Concat(seriesBySub.Keys)
            .Concat(openingSubs)
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        var subOutputs = new List<BudgetPaymentSubCategoryOutput>(includedSubs.Count);
        foreach (var subId in includedSubs)
        {
            var series = seriesBySub.TryGetValue(subId, out var sList)
                ? sList.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.RecurrenceId, StringComparer.Ordinal).ToList()
                : [];
            var payments = paymentsBySub.TryGetValue(subId, out var pList)
                ? pList.OrderBy(p => p.Date, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList()
                : [];
            var totals = totalsBySub.TryGetValue(subId, out var tArr) ? tArr : new decimal[AnnualBudget.Months];
            var monthlyAmount = Math.Round(series.Sum(s => s.MonthlyAmount), 2, MidpointRounding.AwayFromZero);
            var longInterval = series.Any(s => s.LongInterval);

            subOutputs.Add(new BudgetPaymentSubCategoryOutput(
                subId.ToString(),
                monthlyAmount,
                longInterval,
                totals,
                series,
                payments));
        }

        return ApplicationResult<BudgetPaymentsOutput?>.Success(Data: new BudgetPaymentsOutput(
            year,
            account.Currency?.Iso,
            firstOpenMonth,
            lockedList,
            subOutputs));
    }
}
