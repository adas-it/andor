using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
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

/// <summary>One subcategory of the year: 12 planned and 12 realized amounts (null = future).</summary>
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
    decimal?[] Actual);

public sealed record BudgetYear(int Year, int? CurrentMonth, bool HasBudget, IReadOnlyList<BudgetYearLine> Lines, decimal?[] CarryOver);

public sealed class BudgetVsActualService(
    IAccountQueriesRepository accounts,
    ICommandsAnnualBudgetRepository budgets,
    ICommandsSubCategoryRepository subCategories,
    IBudgetActualsQueries actuals,
    IHistoryWindowService history) : IBudgetVsActualService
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
        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        var locked = window.LockedMonths(year);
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
                                line.Actual.Select((v, i) => Hide(v, i)).ToList()))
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
        var today = DateTime.UtcNow;
        int? currentMonth = year == today.Year ? today.Month : null;
        var lastWithActual = LastMonthWithActual(year, today);

        var budget = await budgets.GetAsync(account.Id, year, cancellationToken);
        var planned = (budget?.Lines ?? []).ToDictionary(x => x.SubCategoryId.Value, x => x.Amounts.ToArray());
        var real = await actuals.ByMonthAsync(account.Id.Value, year, cancellationToken);

        // names, categories and order from the account; subcategories gone from it (deleted) from the repository
        var categoryInfo = account.Categories
            .Where(x => x.Category is not null)
            .ToDictionary(x => x.CategoryId.Value, x => x);
        var known = account.SubCategories
            .Where(x => x.SubCategory is not null)
            .ToDictionary(x => x.SubCategoryId.Value, x => x);
        var ids = planned.Keys.Concat(real.Select(x => x.SubCategoryId)).Distinct().ToList();
        var missing = ids.Where(id => !known.ContainsKey(id)).Select(SubCategoryId.Load).ToList();
        var gone = (await subCategories.GetManyIncludingDeletedAsync(missing, cancellationToken)).ToDictionary(x => x.Id.Value);

        var lines = new List<BudgetYearLine>();
        foreach (var id in ids)
        {
            var plan = planned.GetValueOrDefault(id) ?? new decimal[12];
            var actual = ActualByMonth(real.Where(x => x.SubCategoryId == id).Select(x => (x.Month, x.Amount)), lastWithActual);
            if (plan.All(v => v == 0) && actual.All(v => v is null or 0))
            {
                continue; // only subcategories with a plan or spending in the year
            }

            var sub = Describe(id, known, gone);
            if (sub is null)
            {
                continue;
            }

            var info = categoryInfo.GetValueOrDefault(sub.CategoryId);
            var isIncome = (info?.Category ?? sub.Category)?.Type == MovementType.MoneyDeposit;
            lines.Add(new BudgetYearLine(id, sub.Name, sub.CategoryId, info?.EffectiveName ?? sub.Category?.Name.Value ?? string.Empty,
                info?.EffectiveAvatar ?? sub.Category?.Avatar, info?.EffectiveColor ?? sub.Category?.Color, info?.Order ?? int.MaxValue,
                sub.Order, isIncome, plan, actual));
        }

        var startMonth = account.StartYear?.Value == year && account.StartMonth is { } start ? (int)start : 1;
        return new BudgetYear(year, currentMonth, budget is not null, lines, CarryOver(lines, startMonth, lastWithActual));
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
