using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.SubCategories.Repositories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Budgets;

public interface IBudgetVsActualService
{
    Task<ApplicationResult<BudgetVsActualOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken);

    /// <summary>The computed year, shared with the dashboard block (no output shaping, no permission checks).</summary>
    Task<BudgetYear?> YearAsync(Account account, int year, CancellationToken cancellationToken);
}

/// <summary>One subcategory of the year: 12 planned, 12 realized amounts (null = future), opening reserve, and 12 fromSaved amounts.</summary>
public sealed record BudgetYearLine(
    Guid SubCategoryId,
    string Name,
    Guid CategoryId,
    string CategoryName,
    string? Icon,
    string? Color,
    int CategoryOrder,
    int Order,
    bool IsIncome,
    decimal[] Planned,
    decimal?[] Actual,
    decimal OpeningReserve,
    decimal?[] FromSaved);

public sealed record BudgetYear(
    int Year,
    int? CurrentMonth,
    bool HasBudget,
    IReadOnlyList<BudgetYearLine> Lines,
    decimal?[] CarryOver,
    IReadOnlyList<int> LockedMonths);

public sealed class BudgetVsActualService(
    IAccountQueriesRepository accounts,
    ICommandsAnnualBudgetRepository budgets,
    ICommandsSubCategoryRepository subCategories,
    IBudgetActualsQueries actuals,
    IRecurringMovementQueries recurrences,
    IHistoryWindowService history,
    TimeProvider timeProvider) : IBudgetVsActualService
{
    public async Task<ApplicationResult<BudgetVsActualOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Currency | AccountParts.Categories | AccountParts.SubCategories, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<BudgetVsActualOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        if (year is < 2000 or > 2100)
        {
            return ApplicationResult<BudgetVsActualOutput?>.Failure([AccountErrors.BudgetYearOutOfRange()]);
        }

        var computed = (await YearAsync(account, year, cancellationToken))!;
        var locked = computed.LockedMonths;
        decimal? Hide(decimal? value, int index) => locked.Contains(index + 1) ? null : value;

        var sections = computed.Lines
            .GroupBy(x => x.IsIncome)
            .OrderByDescending(g => g.Key) // income first
            .Select(section => new BudgetVsActualSectionOutput(
                section.Key ? "income" : "expense",
                section.GroupBy(x => x.CategoryId)
                    .OrderBy(g => g.First().CategoryOrder).ThenBy(g => g.First().CategoryName)
                    .Select(category => new BudgetVsActualCategoryOutput(
                        category.Key.ToString(),
                        category.First().CategoryName,
                        category.First().Icon,
                        category.First().Color,
                        category.OrderBy(x => x.Order).ThenBy(x => x.Name)
                            .Select(line => new BudgetVsActualSubCategoryOutput(
                                line.SubCategoryId.ToString(),
                                line.Name,
                                line.Planned.Select((v, i) => Hide(v, i)).ToList(),
                                line.Actual.Select((v, i) => Hide(v, i)).ToList(),
                                line.OpeningReserve,
                                line.FromSaved.Select((v, i) => Hide(v, i)).ToList()))
                            .ToList()))
                    .ToList()))
            .ToList();

        var output = new BudgetVsActualOutput(year, account.Currency?.Iso, computed.CurrentMonth, locked,
            computed.CarryOver.Select((v, i) => Hide(v, i)).ToList(), sections)
        {
            HasBudget = computed.HasBudget,
        };
        return ApplicationResult<BudgetVsActualOutput?>.Success(Data: output);
    }

    public async Task<BudgetYear?> YearAsync(Account account, int year, CancellationToken cancellationToken)
    {
        var today = timeProvider.GetUtcNow().UtcDateTime;
        int? currentMonth = year == today.Year ? today.Month : null;
        var lastWithActual = LastMonthWithActual(year, today);

        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        var locked = window.LockedMonths(year);
        var lockedSet = locked.ToHashSet();

        var budget = await budgets.GetAsync(account.Id, year, cancellationToken);
        var budgetLines = (budget?.Lines ?? []).ToDictionary(x => x.SubCategoryId.Value, x => x);
        var real = await actuals.ByMonthAsync(account.Id.Value, year, cancellationToken);
        var longIntervalSubs = await LongIntervalSubCategoriesAsync(account.Id, year, cancellationToken);

        // names, categories and order from the account; subcategories gone from it (deleted) from the repository
        var categoryInfo = account.Categories
            .Where(x => x.Category is not null)
            .ToDictionary(x => x.CategoryId.Value, x => x);
        var known = account.SubCategories
            .Where(x => x.SubCategory is not null)
            .ToDictionary(x => x.SubCategoryId.Value, x => x);
        var ids = budgetLines.Keys.Concat(real.Select(x => x.SubCategoryId)).Distinct().ToList();
        var missing = ids.Where(id => !known.ContainsKey(id)).Select(SubCategoryId.Load).ToList();
        var gone = (await subCategories.GetManyIncludingDeletedAsync(missing, cancellationToken)).ToDictionary(x => x.Id.Value);

        var lines = new List<BudgetYearLine>();
        foreach (var id in ids)
        {
            var budgetLine = budgetLines.GetValueOrDefault(id);
            var plan = budgetLine?.Amounts.ToArray() ?? new decimal[12];
            var openingReserve = budgetLine?.OpeningReserve ?? 0m;
            var actual = ActualByMonth(real.Where(x => x.SubCategoryId == id).Select(x => (x.Month, x.Amount)), lastWithActual);
            if (plan.All(v => v == 0) && actual.All(v => v is null or 0) && openingReserve == 0m)
            {
                continue; // only subcategories with a plan, spending, or opening reserve in the year
            }

            var sub = Describe(id, known, gone);
            if (sub is null)
            {
                continue;
            }

            var info = categoryInfo.GetValueOrDefault(sub.CategoryId);
            var isIncome = (info?.Category ?? sub.Category)?.Type == MovementType.MoneyDeposit;
            var effectiveOpening = isIncome ? 0m : openingReserve;
            var fromSaved = FromSavedByMonth(isIncome, longIntervalSubs.Contains(id), effectiveOpening, plan, actual, lastWithActual, lockedSet);

            lines.Add(new BudgetYearLine(id, sub.Name, sub.CategoryId, info?.EffectiveName ?? sub.Category?.Name.Value ?? string.Empty,
                info?.EffectiveAvatar ?? sub.Category?.Avatar, info?.EffectiveColor ?? sub.Category?.Color, info?.Order ?? int.MaxValue,
                sub.Order, isIncome, plan, actual, effectiveOpening, fromSaved));
        }

        var startMonth = account.StartYear?.Value == year && account.StartMonth is { } start ? (int)start : 1;
        return new BudgetYear(year, currentMonth, budget is not null, lines, CarryOver(lines, startMonth, lastWithActual), locked);
    }

    private async Task<HashSet<Guid>> LongIntervalSubCategoriesAsync(AccountId accountId, int year, CancellationToken cancellationToken)
    {
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        var active = await recurrences.ActiveByAccountAsync(accountId, cancellationToken);
        var result = new HashSet<Guid>();

        foreach (var r in active)
        {
            var rule = r.Rule;
            if (!rule.IsLongInterval)
            {
                continue;
            }

            if (!rule.DatesUntil(r.EffectiveStartDate, yearEnd).Any(d => d >= yearStart))
            {
                continue;
            }

            if (r.SubCategoryId is { } singleSub)
            {
                result.Add(singleSub);
            }
            else
            {
                foreach (var line in r.Lines)
                {
                    result.Add(line.SubCategoryId);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Part of each month's realized spending covered by what was set aside earlier (spec repeticao-e-reserva §8).
    /// Only expense subcategories with a long-interval recurrence in the year or <c>openingReserve &gt; 0</c> use reserve;
    /// others return 0. Future and locked months are null; locked months contribute 0 to the reserve calculation.
    /// </summary>
    private static decimal?[] FromSavedByMonth(
        bool isIncome,
        bool isLongInterval,
        decimal openingReserve,
        decimal[] plan,
        decimal?[] actual,
        int lastWithActual,
        HashSet<int> lockedMonths)
    {
        var result = new decimal?[12];
        var usesReserve = !isIncome && (isLongInterval || openingReserve > 0m);

        if (!usesReserve)
        {
            for (var m = 0; m < 12; m++)
            {
                result[m] = m + 1 <= lastWithActual && !lockedMonths.Contains(m + 1) ? 0m : null;
            }

            return result;
        }

        var calcPlan = new decimal[12];
        var calcActual = new decimal[12];
        for (var m = 0; m < 12; m++)
        {
            if (lockedMonths.Contains(m + 1))
            {
                continue;
            }

            calcPlan[m] = plan[m];
            calcActual[m] = actual[m] ?? 0m;
        }

        var reserve = ReserveCalculator.Calculate(calcPlan, calcActual, openingReserve, 1);
        for (var m = 0; m < 12; m++)
        {
            result[m] = m + 1 <= lastWithActual && !lockedMonths.Contains(m + 1) ? reserve.FromSaved[m] : null;
        }

        return result;
    }

    private static int LastMonthWithActual(int year, DateTime today)
    {
        if (year < today.Year)
        {
            return 12;
        }

        return year > today.Year ? 0 : today.Month;
    }

    /// <summary>The realized amounts of a subcategory; null for the months that have not started.</summary>
    private static decimal?[] ActualByMonth(IEnumerable<(int Month, decimal Amount)> amounts, int lastWithActual)
    {
        var actual = new decimal?[12];
        for (var m = 1; m <= 12; m++)
        {
            actual[m - 1] = m <= lastWithActual ? 0 : null;
        }

        foreach (var (month, amount) in amounts)
        {
            actual[month - 1] = month <= lastWithActual ? (actual[month - 1] ?? 0) + amount : null;
        }

        return actual;
    }

    private sealed record SubCategoryDescription(string Name, Guid CategoryId, int Order, Domain.Categories.Category? Category);

    private static SubCategoryDescription? Describe(Guid id, IReadOnlyDictionary<Guid, AccountSubCategory> known,
        IReadOnlyDictionary<Guid, Domain.SubCategories.SubCategory> gone)
    {
        if (known.TryGetValue(id, out var link))
        {
            return new SubCategoryDescription(link.EffectiveName, link.RequiredSubCategory.CategoryId.Value, link.Order,
                link.RequiredSubCategory.Category);
        }

        return gone.TryGetValue(id, out var sub)
            ? new SubCategoryDescription(sub.Name.Value ?? string.Empty, sub.CategoryId.Value, int.MaxValue, sub.Category)
            : null;
    }

    /// <summary>"Resultado acumulado dos meses anteriores": realized income − expenses since January (or the start month).</summary>
    private static decimal?[] CarryOver(List<BudgetYearLine> lines, int startMonth, int lastWithActual)
    {
        var carry = new decimal?[12];
        decimal running = 0;
        for (var m = 1; m <= 12; m++)
        {
            if (m - 1 <= lastWithActual)
            {
                carry[m - 1] = m <= startMonth ? 0 : running;
            }

            if (m >= startMonth && m <= lastWithActual)
            {
                running += lines.Sum(l => (l.IsIncome ? 1 : -1) * (l.Actual[m - 1] ?? 0));
            }
        }

        return carry;
    }
}
