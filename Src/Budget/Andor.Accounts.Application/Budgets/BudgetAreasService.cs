using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.BudgetAreas.Repositories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Budgets;

public interface IBudgetAreasService
{
    /// <summary>The areas of the account with the planned and realized amounts of <paramref name="year"/>.</summary>
    Task<ApplicationResult<BudgetAreasOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken);

    /// <summary>Replaces every area (sum of percents 100, a subcategory in one area only).</summary>
    Task<ApplicationResult<BudgetAreasOutput?>> SaveAsync(AccountId accountId, int year, SaveBudgetAreasInput input,
        ApplicationUser currentUser, CancellationToken cancellationToken);

    /// <summary>Back to the default areas.</summary>
    Task<ApplicationResult<BudgetAreasOutput?>> ResetAsync(AccountId accountId, int year, ApplicationUser currentUser,
        CancellationToken cancellationToken);
}

/// <summary>
/// Metas por área: how the income should be split. Planned and realized come from <see cref="IBudgetVsActualService.YearAsync"/>
/// (same lines, same locked months hidden), so the area totals add up to the expenses of <c>vs-actual</c>.
/// </summary>
public sealed class BudgetAreasService(
    ActorRegistry registry,
    IAccountQueriesRepository accounts,
    ICommandsBudgetAreaRepository areas,
    IBudgetVsActualService vsActual,
    IHistoryWindowService history,
    IDashboardQueries dashboardQueries) : IBudgetAreasService
{
    private readonly IActorRef _manager = registry.Get<BudgetAreasManagerActor>();

    public async Task<ApplicationResult<BudgetAreasOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken)
    {
        if (year is < 2000 or > 2100)
        {
            return ApplicationResult<BudgetAreasOutput?>.Failure([AccountErrors.BudgetYearOutOfRange()]);
        }

        var account = await LoadAsync(accountId, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<BudgetAreasOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var plan = await areas.GetAsync(accountId, cancellationToken)
                   ?? BudgetAreaPlan.Default(accountId, BudgetAreasActor.Spending(account));
        return ApplicationResult<BudgetAreasOutput?>.Success(Data: await ToOutputAsync(account, year, plan, cancellationToken));
    }

    public async Task<ApplicationResult<BudgetAreasOutput?>> SaveAsync(AccountId accountId, int year, SaveBudgetAreasInput input,
        ApplicationUser currentUser, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<BudgetAreasOutput?>.Success();
        if (year is < 2000 or > 2100)
        {
            return response.AddError(AccountErrors.BudgetYearOutOfRange());
        }

        if ((input.Areas ?? []).Any(x => x is null || (x.SubCategoryIds ?? []).Any(id => id == Guid.Empty)) ||
            (input.DeductionSubCategoryIds ?? []).Any(id => id == Guid.Empty))
        {
            return response.AddError(AccountErrors.BudgetAreasInvalid());
        }

        var values = (input.Areas ?? [])
            .Select(x => new BudgetAreaValues(x.Id, x.Name ?? string.Empty, x.Color ?? string.Empty, x.Percent, x.IsDefault,
                x.IsSavings, [.. (x.SubCategoryIds ?? []).Select(SubCategoryId.Load)]))
            .ToList();

        var (result, plan) = await _manager.Ask<(DomainResult, BudgetAreaPlan?)>(
            new SaveBudgetAreasCommand(accountId, values, input.DeductionSubCategoryIds?.Select(SubCategoryId.Load).ToList(), currentUser, cancellationToken), cancellationToken);
        return await RespondAsync(accountId, year, result, plan, response, cancellationToken);
    }

    public async Task<ApplicationResult<BudgetAreasOutput?>> ResetAsync(AccountId accountId, int year, ApplicationUser currentUser,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<BudgetAreasOutput?>.Success();
        if (year is < 2000 or > 2100)
        {
            return response.AddError(AccountErrors.BudgetYearOutOfRange());
        }

        var (result, plan) = await _manager.Ask<(DomainResult, BudgetAreaPlan?)>(
            new ResetBudgetAreasCommand(accountId, currentUser, cancellationToken), cancellationToken);
        return await RespondAsync(accountId, year, result, plan, response, cancellationToken);
    }

    private async Task<ApplicationResult<BudgetAreasOutput?>> RespondAsync(AccountId accountId, int year, DomainResult result,
        BudgetAreaPlan? plan, ApplicationResult<BudgetAreasOutput?> response, CancellationToken cancellationToken)
    {
        if (result.IsFailure || plan is null)
        {
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        var account = await LoadAsync(accountId, cancellationToken);
        return response.SetData(await ToOutputAsync(account!, year, plan, cancellationToken));
    }

    private Task<Account?> LoadAsync(AccountId accountId, CancellationToken cancellationToken)
        => accounts.GetPartialAsync(accountId, AccountParts.Currency | AccountParts.Categories | AccountParts.SubCategories,
            cancellationToken);

    private async Task<BudgetAreasOutput> ToOutputAsync(Account account, int year, BudgetAreaPlan plan, CancellationToken cancellationToken)
    {
        var computed = await vsActual.YearAsync(account, year, cancellationToken);
        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        var lockedMonths = window.LockedMonths(year);
        var totals = BudgetAreaTotals.Of(plan, computed?.Lines ?? [], lockedMonths);
        var netInvestments = await dashboardQueries.NetInvestmentTransfersAsync(account.Id.Value, year, lockedMonths, cancellationToken);
        var spending = BudgetAreasActor.Spending(account).Select(x => x.Id).ToList();

        var output = plan.Areas
            .Select(area =>
            {
                var (planned, actual) = totals.ByArea.GetValueOrDefault(area.Id);
                if (area.IsSavings)
                {
                    actual += netInvestments;
                }
                return new BudgetAreaOutput(area.Id.ToString(), area.Name, area.Color, area.Percent, area.Order, area.IsDefault,
                    area.IsSavings, [.. plan.SubCategoriesOf(area, spending).Select(x => x.ToString())], planned, actual);
            })
            .ToList();

        return new BudgetAreasOutput(year, account.Currency?.Iso, plan.IsCustomized, totals.PlannedIncome, totals.ActualIncome,
            totals.PlannedDeductions, totals.ActualDeductions,
            [.. spending.Where(plan.IsDeduction).Select(x => x.ToString())], output);
    }
}

/// <summary>The planned and realized amounts of the year per area, and the income and deductions that make the net income.</summary>
public sealed record BudgetAreaTotals(
    IReadOnlyDictionary<Guid, (decimal Planned, decimal Actual)> ByArea,
    decimal PlannedIncome,
    decimal ActualIncome,
    decimal PlannedDeductions,
    decimal ActualDeductions)
{
    /// <summary>
    /// Each expense line goes to the area of its subcategory (a deleted one, linked to nothing, to the default area);
    /// the income minus the deductions of the plan, which are in no area, makes the base. Months in <paramref name="lockedMonths"/> are left out, as <c>vs-actual</c> hides them.
    /// </summary>
    public static BudgetAreaTotals Of(BudgetAreaPlan plan, IEnumerable<BudgetYearLine> lines, IReadOnlyCollection<int> lockedMonths)
    {
        var byArea = plan.Areas.ToDictionary(x => x.Id, _ => (Planned: 0m, Actual: 0m));
        decimal plannedIncome = 0, actualIncome = 0, plannedDeductions = 0, actualDeductions = 0;

        foreach (var line in lines)
        {
            decimal planned = 0, actual = 0;
            for (var m = 0; m < 12; m++)
            {
                if (lockedMonths.Contains(m + 1))
                {
                    continue;
                }

                planned += line.Planned.ElementAtOrDefault(m);
                actual += line.Actual.ElementAtOrDefault(m) ?? 0;
            }

            if (line.IsIncome)
            {
                plannedIncome += planned;
                actualIncome += actual;
                continue;
            }

            var subCategoryId = SubCategoryId.Load(line.SubCategoryId);
            if (plan.IsDeduction(subCategoryId))
            {
                plannedDeductions += planned;
                actualDeductions += actual;
                continue;
            }

            var area = plan.AreaOf(subCategoryId).Id;
            var (p, a) = byArea[area];
            byArea[area] = (p + planned, a + actual);
        }

        return new BudgetAreaTotals(byArea, plannedIncome, actualIncome, plannedDeductions, actualDeductions);
    }
}
