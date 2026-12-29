using System.ComponentModel;
using System.Globalization;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Authorizations.Domain.Permissions;
using ModelContextProtocol.Server;

namespace Andor.Accounts.RestApi.Mcp;

/// <summary>Movements that repeat and what the budget keeps for them (docs/docs/domains/mcp.md).</summary>
[McpServerToolType]
public sealed class RepeatAndBudgetMcpTools(
    McpAccess access,
    IBudgetPaymentsService payments,
    IAnnualBudgetService budgets,
    IAccountSubCategoriesQueriesService subCategories,
    IFinancialMovementCommandsService movements)
{
    private const int Months = 12;

    [McpServerTool(Name = "list_repeating_payments", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "List repeating payments")]
    [Description("The expenses of a year that repeat, by subcategory: the rule of each one, what it takes per month (monthlyAmount, the " +
                 "value to set aside for a bill that is not monthly) and its payments in the year. A payment without movementId is only a " +
                 "forecast. Needs the permission to see budgets and movements.")]
    public async Task<string> ListRepeatingPaymentsAsync(
        [Description("Account id from list_accounts.")] string account_id,
        [Description("Year, e.g. 2026.")] int year,
        CancellationToken cancellationToken)
    {
        var allowed = await access.PlanningAsync(account_id, false, cancellationToken);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        if (await access.AccountAsync(account_id, AccountPermissions.Transactions.View, cancellationToken) is null)
        {
            return McpAccess.NoAccess;
        }

        var result = await payments.GetAsync(id, year, cancellationToken);
        if (result.IsFailure || result.Data is not { } data)
        {
            return McpAccess.Refused(result.Errors.Select(e => e.Message));
        }

        var names = ((await subCategories.GetByAccountIdAndSubCategoryAsync(new ListSubCategoriesQuery { AccountId = id, PerPage = 500 },
            cancellationToken)).Data?.Items ?? []).ToDictionary(s => s.Id, s => s.Name);
        return McpAccess.Answer(new
        {
            data.Year,
            data.Currency,
            monthsOutsideThePlan = data.LockedMonths,
            subcategories = data.SubCategories.Where(s => s.Series.Count > 0).Select(s => new
            {
                subcategoryId = s.SubCategoryId,
                subcategory = names.GetValueOrDefault(s.SubCategoryId),
                s.MonthlyAmount,
                notMonthly = s.LongInterval,
                series = s.Series.Select(r => new { r.Name, r.Value, r.MonthlyAmount, nextMovementId = r.NextMovementId, r.Rule }),
                payments = s.Payments.Select(p => new { p.Date, p.Name, p.Value, p.Status, p.MovementId }),
            }),
        });
    }

    [McpServerTool(Name = "set_movement_repeat", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false,
        Title = "Change how a movement repeats")]
    [Description("Makes a movement repeat like a calendar event, changes its rule from this movement on, or stops it. Confirm with the person " +
                 "first, and say what happens: a new rule replaces the planned movements after this one, even the ones they edited; stopping " +
                 "removes the planned ones after it that nobody edited. A realized movement stays. When its date does not fit the rule, " +
                 "the movement moves to the next date that does. Not for transfers, installments or card bill payments.")]
    public async Task<string> SetMovementRepeatAsync(
        [Description("Account id from list_accounts.")] string account_id,
        [Description("Movement id from list_movements or list_repeating_payments.")] string movement_id,
        [Description("week, month, year, or none to stop.")] string unit,
        [Description("Every how many weeks, months or years, e.g. 2 with month = every two months.")] int every = 1,
        [Description("Only with week: the days, 0 = Sunday to 6 = Saturday.")] int[]? weekdays = null,
        [Description("Only with month: day = the same day of the month (default); weekday = the same weekday, e.g. the second Tuesday.")]
        string month_by = "day",
        [Description("Last date, yyyy-MM-dd. Not together with count.")] string? end_date = null,
        [Description("How many times in all. Not together with end_date.")] int? count = null,
        CancellationToken cancellationToken = default)
    {
        var allowed = await access.PlanningAsync(account_id, true, cancellationToken, AccountPermissions.Transactions.Edit);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        DateOnly? end = null;
        if (!string.IsNullOrWhiteSpace(end_date))
        {
            if (!DateOnly.TryParseExact(end_date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return McpAccess.Error("invalid_date");
            }

            end = parsed;
        }

        if (!Guid.TryParse(movement_id, out var movement))
        {
            return McpAccess.Error("invalid_arguments");
        }

        var stop = string.Equals(unit?.Trim(), "none", StringComparison.OrdinalIgnoreCase);
        var result = await movements.PatchAsync(new PatchFinancialMovementCommand(id, FinancialMovementId.Load(movement), access.User, cancellationToken)
        {
            OriginDetail = FinancialMovementOriginDetails.Claude,
            StopRepeating = stop,
            Repeat = stop ? null : new MovementRepeatInput(unit ?? string.Empty, every, weekdays?.ToList(), month_by, end, count),
        });
        return result.IsFailure || result.Data is not { } saved
            ? McpAccess.Refused(result.Errors.Select(e => e.Message))
            : McpAccess.Answer(new { ok = true, id = saved.Id, date = saved.Date, repeats = saved.IsRecurring, rule = saved.Repeat });
    }

    [McpServerTool(Name = "set_budget_line", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false,
        Title = "Change the budget of a subcategory")]
    [Description("Changes what is planned per month for one subcategory in a year, and what was already set aside for it on January 1. The " +
                 "monthly amount of a bill that is not monthly is what to set aside each month (monthlyAmount in list_repeating_payments). " +
                 "Say the current values, from get_budget_vs_actual, and confirm the new ones with the person first. The rest of the budget stays.")]
    public async Task<string> SetBudgetLineAsync(
        [Description("Account id from list_accounts.")] string account_id,
        [Description("Year, e.g. 2026.")] int year,
        [Description("Subcategory id from list_categories.")] string subcategory_id,
        [Description("Planned amount for each of the months, zero or more.")] decimal? amount = null,
        [Description("The months that change, 1 = January. Needed with amount.")] int[]? months = null,
        [Description("Already set aside on January 1, zero or more.")] decimal? opening_reserve = null,
        CancellationToken cancellationToken = default)
    {
        var allowed = await access.PlanningAsync(account_id, true, cancellationToken);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        if (amount is null && opening_reserve is null)
        {
            return McpAccess.Error("nothing_to_change");
        }

        var chosen = (months ?? []).Distinct().ToList();
        if (!Guid.TryParse(subcategory_id, out var subCategory) || (amount is null) != (chosen.Count == 0)
            || chosen.Exists(m => m is < 1 or > Months) || amount < 0 || opening_reserve < 0)
        {
            return McpAccess.Error("invalid_arguments");
        }

        var current = await budgets.GetAsync(id, year, cancellationToken);
        if (current.IsFailure || current.Data is not { } budget)
        {
            return McpAccess.Refused(current.Errors.Select(e => e.Message));
        }

        if (chosen.Exists(budget.LockedMonths.Contains))
        {
            return McpAccess.Error("month_outside_the_plan");
        }

        // the year is saved whole: every other line goes back as it is, and the version refuses a save made in between
        var lines = budget.Lines.Select(l => new AnnualBudgetLineInput(Guid.Parse(l.SubCategoryId), l.Amounts)).ToList();
        var index = lines.FindIndex(l => l.SubCategoryId == subCategory);
        var amounts = index < 0 ? new decimal[Months] : [.. lines[index].Amounts];
        chosen.ForEach(m => amounts[m - 1] = amount!.Value);
        var line = new AnnualBudgetLineInput(subCategory, amounts, opening_reserve);
        if (index < 0)
        {
            lines.Add(line);
        }
        else
        {
            lines[index] = line;
        }

        var saved = await budgets.SaveAsync(id, year, new SaveAnnualBudgetInput { Version = budget.Version, Lines = lines }, access.User, cancellationToken);
        if (saved.IsFailure)
        {
            return McpAccess.Refused(saved.Errors.Select(e => e.Message));
        }

        var kept = saved.Data?.Lines.FirstOrDefault(l => Guid.Parse(l.SubCategoryId) == subCategory);
        return McpAccess.Answer(new
        {
            ok = true,
            year,
            subcategoryId = subCategory,
            // as when it is read, the months outside the plan are not shown
            planned = (kept?.Amounts ?? new decimal[Months]).Select((a, i) => budget.LockedMonths.Contains(i + 1) ? 0m : a),
            openingReserve = kept?.OpeningReserve ?? 0m,
        });
    }
}
