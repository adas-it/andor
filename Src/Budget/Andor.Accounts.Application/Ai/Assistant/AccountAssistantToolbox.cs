using System.Globalization;
using System.Text.Json;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain.Permissions;

namespace Andor.Accounts.Application.Ai.Assistant;

/// <summary>
/// Larito's tools: read-only, over the query services the screens use, so a month outside the plan's history stays
/// locked and the budget needs <c>Budgets.View</c> as on the screens. The account and the user are fixed here.
/// </summary>
public sealed class AccountAssistantToolbox(
    AccountId accountId,
    Guid userId,
    IDashboardService dashboard,
    IAccountFinancialMovementsQueriesService movements,
    IBudgetVsActualService budget,
    IMemberPermissions permissions) : IAssistantToolbox
{
    public const string MonthOverview = "get_month_overview";
    public const string ListMovements = "list_movements";
    public const string BudgetVsActual = "get_budget_vs_actual";
    public const int PageSize = 50;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static JsonElement Schema(object value) => JsonSerializer.SerializeToElement(value);

    private static readonly JsonElement Year = Schema(new { type = "integer", minimum = 2000, maximum = 2100 });
    private static readonly JsonElement Month = Schema(new { type = "integer", minimum = 1, maximum = 12, description = "1 = January" });

    public IReadOnlyList<AssistantToolSpec> Specs { get; } =
    [
        new(MonthOverview,
            "The month of the account: balance, spending (all, on cards, planned), key figures, spending by category " +
            "(with category ids), the budget of the month when the person may see budgets, and the open card bills.",
            new Dictionary<string, JsonElement> { ["year"] = Year, ["month"] = Month }, ["year", "month"]),
        new(ListMovements,
            $"The movements of a month, newest first, {PageSize} per page, with the totals of the month. Filter by type, " +
            "category id (from get_month_overview), status or a text in the name.",
            new Dictionary<string, JsonElement>
            {
                ["year"] = Year,
                ["month"] = Month,
                ["type"] = Schema(new { type = "string", @enum = new[] { "expense", "income", "transfer" } }),
                ["category_id"] = Schema(new { type = "string", description = "A category id from get_month_overview." }),
                ["status"] = Schema(new { type = "string", @enum = new[] { "realized", "planned" } }),
                ["search"] = Schema(new { type = "string", description = "Part of the movement name." }),
                ["page"] = Schema(new { type = "integer", minimum = 0, description = "0 = first page." }),
            }, ["year", "month"]),
        new(BudgetVsActual,
            "The budget of a year against what was realized, by category and month (planned, actual, carry over).",
            new Dictionary<string, JsonElement> { ["year"] = Year }, ["year"]),
    ];

    public async Task<string> RunAsync(string name, JsonElement input, CancellationToken cancellationToken)
    {
        try
        {
            return name switch
            {
                MonthOverview => await MonthOverviewAsync(input, cancellationToken),
                ListMovements => await ListMovementsAsync(input, cancellationToken),
                BudgetVsActual => await BudgetVsActualAsync(input, cancellationToken),
                _ => Error("unknown_tool"),
            };
        }
        catch (InvalidPeriodException)
        {
            return Error("invalid_period");
        }
    }

    private async Task<string> MonthOverviewAsync(JsonElement input, CancellationToken cancellationToken)
    {
        var (year, month) = (YearOf(input), MonthOf(input));
        var result = await dashboard.GetAsync(accountId, year, month, 15, cancellationToken);
        if (result.Data is not { } d)
        {
            return Error("not_found");
        }

        return Serialize(new
        {
            year,
            month,
            d.Currency,
            d.Locked,
            d.Balance,
            d.Spending,
            d.Kpis,
            d.ByCategory,
            d.Budget,
            d.Cards,
            d.OpenCardsTotal,
        });
    }

    private async Task<string> ListMovementsAsync(JsonElement input, CancellationToken cancellationToken)
    {
        var query = new ListFinancialMovementsQuery
        {
            AccountId = accountId,
            Year = YearOf(input),
            Month = MonthOf(input),
            Page = Math.Max(Int(input, "page") ?? 0, 0),
            PerPage = PageSize,
            Order = Andor.Foundation.Application.Queries.SearchOrder.Desc,
            Type = Text(input, "type"),
            Status = Text(input, "status"),
            Search = Text(input, "search"),
            CategoryId = Guid.TryParse(Text(input, "category_id"), out var category) ? category : null,
        };
        var result = await movements.GetByAccountIdAndFinancialMovementAsync(query, cancellationToken);
        if (result.Data is not { } list)
        {
            return Error("not_found");
        }

        return Serialize(new
        {
            query.Year,
            query.Month,
            list.Locked,
            page = query.Page,
            total = list.Total,
            hasMore = (query.Page + 1) * PageSize < list.Total,
            monthTotals = list.Summary?.Month,
            items = list.Items.Select(m => new
            {
                id = m.Id,
                date = m.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                m.Name,
                m.Value,
                type = m.Kind,
                status = m.StatusCode,
                category = m.Category?.Name,
                categoryId = m.Category?.Id,
                subCategory = m.SubCategory?.Name,
                subCategoryId = m.SubCategory?.Id,
                paymentMethod = m.PaymentMethod.Name,
                member = m.CreatedBy?.Name,
                installment = m.Installment is { } i ? $"{i.Number}/{i.Total}" : null,
                bill = m.Invoice is { } b ? $"{b.Year:0000}-{b.Month:00}" : null,
                split = m.Split?.Lines.Select(l => new { l.Category, l.SubCategory, l.Value }),
            }),
        });
    }

    private async Task<string> BudgetVsActualAsync(JsonElement input, CancellationToken cancellationToken)
    {
        var year = YearOf(input);
        if (!await permissions.HasAsync(accountId.Value, userId, AccountPermissions.Budgets.View, cancellationToken))
        {
            return Error("no_permission");
        }

        var result = await budget.GetAsync(accountId, year, cancellationToken);
        return result.Data is { } data ? Serialize(data) : Error("not_found");
    }

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    private static string Error(string code) => Serialize(new { error = code });

    private static int YearOf(JsonElement input)
        => Int(input, "year") is { } year and >= 2000 and <= 2100 ? year : throw new InvalidPeriodException();

    private static int MonthOf(JsonElement input)
        => Int(input, "month") is { } month and >= 1 and <= 12 ? month : throw new InvalidPeriodException();

    private static int? Int(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.TryGetInt32(out var number)
            ? number
            : null;

    private static string? Text(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
           !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private sealed class InvalidPeriodException : Exception;
}
