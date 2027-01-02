using System.Globalization;
using System.Text.Json;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain.Permissions;

namespace Andor.Accounts.Application.Ai.Assistant;

/// <summary>
/// What a person who may edit movements adds to the tools: the subcategories to move to and, when one is waiting in the
/// chat, the (already validated) file to attach.
/// </summary>
public sealed record AssistantEdits(IAccountSubCategoriesQueriesService SubCategories, AssistantAttachmentInput? File, DateTime UtcNow);

/// <summary>
/// Larito's tools, over the query services the screens use, so a month outside the plan's history stays locked and
/// the budget needs <c>Budgets.View</c> as on the screens. The account and the user are fixed here. No tool writes:
/// with <paramref name="edits"/> (the person may edit movements) a change can be proposed, and so can attaching the
/// file waiting in the chat; both are applied only when the person confirms them in the app. <paramref name="documents"/>
/// adds the tools around documents and <paramref name="reminders"/> the one for reminders (the chat has them, the MCP server has
/// its own).
/// </summary>
public sealed class AccountAssistantToolbox(
    AccountId accountId,
    Guid userId,
    IDashboardService dashboard,
    IAccountFinancialMovementsQueriesService movements,
    IBudgetVsActualService budget,
    IMemberPermissions permissions,
    AssistantEdits? edits = null,
    DocumentAssistantTools? documents = null,
    ReminderAssistantTools? reminders = null) : IAssistantToolbox
{
    public const string MonthOverview = "get_month_overview";
    public const string ListMovements = "list_movements";
    public const string BudgetVsActual = "get_budget_vs_actual";
    public const string ListCategories = "list_categories";
    public const string ProposeChange = "propose_movement_change";
    public const string ProposeAttachment = "propose_attachment";
    public const int PageSize = 50;
    public const int MaxProposals = 50;

    private readonly List<AssistantChangeOutput> _proposals = [];

    /// <summary>The changes waiting for the person's confirmation.</summary>
    public IReadOnlyList<AssistantChangeOutput> Proposals => _proposals;

    /// <summary>Where the waiting file would be attached, for the person to confirm. One file goes to one movement.</summary>
    public AssistantAttachmentProposalOutput? AttachmentProposal { get; private set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static JsonElement Schema(object value) => JsonSerializer.SerializeToElement(value);

    private static readonly JsonElement Year = Schema(new { type = "integer", minimum = 2000, maximum = 2100 });
    private static readonly JsonElement Month = Schema(new { type = "integer", minimum = 1, maximum = 12, description = "1 = January" });

    public IReadOnlyList<AssistantToolSpec> Specs =>
    [
        .. ReadSpecs,
        .. edits is null ? [] : ChangeSpecs,
        .. edits is { File: not null } ? [AttachmentSpec] : Array.Empty<AssistantToolSpec>(),
        .. documents?.Specs ?? [],
        .. reminders?.Specs ?? [],
    ];

    private static readonly AssistantToolSpec AttachmentSpec = new(ProposeAttachment,
        "Proposes attaching the waiting file to one movement: nothing is attached until the person presses Confirm under " +
        "your answer. The file goes to one movement: a second call replaces the first.",
        new Dictionary<string, JsonElement>
        {
            ["movement_id"] = Schema(new { type = "string", description = "A movement id from list_movements." }),
            ["kind"] = Schema(new { type = "string", @enum = new[] { "invoice", "receipt" },
                description = "receipt = proof of payment, it marks a due planned movement as realized; invoice = the bill, " +
                              "and what to send when the person did not say which." }),
        }, ["movement_id", "kind"]);

    private static readonly IReadOnlyList<AssistantToolSpec> ChangeSpecs =
    [
        new(ListCategories,
            "The categories and subcategories of the account that are in use, with the subcategory ids " +
            "propose_movement_change takes.",
            new Dictionary<string, JsonElement>(), []),
        new(ProposeChange,
            "Proposes a change to one movement: nothing changes until the person presses Confirm under your answer. " +
            "Send only what changes. Call it once per movement.",
            new Dictionary<string, JsonElement>
            {
                ["movement_id"] = Schema(new { type = "string", description = "A movement id from list_movements." }),
                ["subcategory_id"] = Schema(new { type = "string", description = "From list_categories, same type as the movement." }),
                ["date"] = Schema(new { type = "string", description = "New date, yyyy-MM-dd." }),
                ["value"] = Schema(new { type = "number", description = "New value, positive." }),
                ["name"] = Schema(new { type = "string", description = "New name." }),
                ["description"] = Schema(new { type = "string", description = "New description." }),
                ["apply_to"] = Schema(new { type = "string", @enum = new[] { "this", "following", "all" },
                    description = "Installments: which of the purchase; name, description and category only." }),
            }, ["movement_id"]),
    ];

    private static readonly IReadOnlyList<AssistantToolSpec> ReadSpecs =
    [
        new(MonthOverview,
            "The month of the account: balance, spending (all, on cards, planned), key figures, spending by category " +
            "(with category ids), the budget of the month when the person may see budgets (including fromSaved: compare " +
            "actual against planned + fromSaved before saying a category went over budget), and the open card bills.",
            new Dictionary<string, JsonElement> { ["year"] = Year, ["month"] = Month }, ["year", "month"]),
        new(ListMovements,
            $"The movements of a month, newest first, {PageSize} per page, with the totals of the month. Filter by type, " +
            "category id (from get_month_overview), status or a text in the name or description. \"attachments\" are the files " +
            "each movement already has (empty: none).",
            new Dictionary<string, JsonElement>
            {
                ["year"] = Year,
                ["month"] = Month,
                ["type"] = Schema(new { type = "string", @enum = new[] { "expense", "income", "transfer" } }),
                ["category_id"] = Schema(new { type = "string", description = "A category id from get_month_overview." }),
                ["status"] = Schema(new { type = "string", @enum = new[] { "realized", "planned" } }),
                ["search"] = Schema(new { type = "string", description = "Part of the movement name or description." }),
                ["page"] = Schema(new { type = "integer", minimum = 0, description = "0 = first page." }),
            }, ["year", "month"]),
        new(BudgetVsActual,
            "The budget of a year against what was realized, by category and month (planned, actual, openingReserve, " +
            "fromSaved, carry over). For expense subcategories with a long-interval bill or openingReserve, fromSaved is " +
            "the part of the month's actual covered by what was set aside earlier: compare actual against planned + " +
            "fromSaved before saying a month went over budget. For the year total, only openingReserve adds (never sum " +
            "monthly fromSaved).",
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
                ListCategories when edits is not null => await ListCategoriesAsync(edits.SubCategories, cancellationToken),
                ProposeChange when edits is not null => await ProposeChangeAsync(edits.SubCategories, input, cancellationToken),
                ProposeAttachment when edits is { File: { } file } => await ProposeAttachmentAsync(file, edits.UtcNow, input, cancellationToken),
                ReminderAssistantTools.ProposeReminder when reminders is not null => await reminders.RunAsync(name, input, cancellationToken),
                _ => documents is null ? Error("unknown_tool") : await documents.RunAsync(name, input, cancellationToken),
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
                date = Day(m.Date),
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
                isRecurring = m.IsRecurring,
                discount = m.Discount is { } d
                    ? new
                    {
                        d.Value,
                        d.Kind,
                        expectedAt = d.ExpectedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        d.Destination,
                        d.Status,
                        d.CreditMovementId,
                    }
                    : null,
                grossValue = m.GrossValue,
                cashbackOf = m.CashbackOf,
                cardCredit = m.CardCredit is { } cc
                    ? new { cc.Kind, cc.OriginalPurchaseId, cc.OffsetsExpense }
                    : null,
                attachments = m.Attachments.Select(a => new { a.Kind, name = a.FileName, bytes = a.SizeBytes }),
                split = m.Split?.Lines.Select(l => new { l.Category, l.SubCategory, l.SubCategoryId, l.Value, l.Description }),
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

    private async Task<string> ListCategoriesAsync(IAccountSubCategoriesQueriesService subCategories, CancellationToken cancellationToken)
    {
        var result = await subCategories.GetByAccountIdAndSubCategoryAsync(
            new ListSubCategoriesQuery { AccountId = accountId, PerPage = 500 }, cancellationToken);
        return Serialize((result.Data?.Items ?? []).Select(s => new
        {
            subcategoryId = s.Id,
            subcategory = s.Name,
            category = s.Category.Name,
            type = s.Category.Type?.Name,
        }));
    }

    /// <summary>The movement of <c>movement_id</c>; null when it is not in this account or is in the trash.</summary>
    private async Task<FinancialMovementOutput?> MovementOfAsync(JsonElement input, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(Text(input, "movement_id"), out var movementId))
        {
            return null;
        }

        var found = await movements.GetByAccountIdAndFinancialMovementIdAsync(accountId, FinancialMovementId.Load(movementId),
            cancellationToken);
        return found.Data is { DeletedAt: null } movement ? movement : null;
    }

    private async Task<string> ProposeAttachmentAsync(AssistantAttachmentInput file, DateTime utcNow, JsonElement input,
        CancellationToken cancellationToken)
    {
        if (await MovementOfAsync(input, cancellationToken) is not { } movement)
        {
            return Error("movement_not_found");
        }

        if (Text(input, "kind") is not ("invoice" or "receipt"))
        {
            return Error("invalid_kind");
        }

        // the file id is the one of the request, never one the model wrote
        AttachmentProposal = new AssistantAttachmentProposalOutput(file.FileId!, movement.Id, movement.Name, Day(movement.Date),
            movement.Value, Text(input, "kind")!,
            FinancialMovementAttachment.ReceiptRealizes(movement.StatusCode == "realized", movement.Date, utcNow),
            [.. movement.Attachments.Select(a => a.Kind).Distinct()]);
        return Serialize(new { proposed = true, waitingFor = "the person's confirmation" });
    }

    private async Task<string> ProposeChangeAsync(IAccountSubCategoriesQueriesService subCategories, JsonElement input,
        CancellationToken cancellationToken)
    {
        if (await MovementOfAsync(input, cancellationToken) is not { } movement)
        {
            return Error("movement_not_found");
        }

        var movementId = movement.Id;

        SubCategoryOutput? target = null;
        if (Text(input, "subcategory_id") is { } subCategory)
        {
            target = Guid.TryParse(subCategory, out var id)
                ? (await subCategories.GetByAccountIdAndSubCategoryIdAsync(accountId, SubCategoryId.Load(id), cancellationToken)).Data
                : null;
            if (target is null)
            {
                return Error("subcategory_not_found");
            }
        }

        string? day = null;
        if (Text(input, "date") is { } date)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                return Error("invalid_date");
            }

            day = date;
        }

        decimal? value = null;
        if (input.TryGetProperty("value", out var number))
        {
            if (number.ValueKind != JsonValueKind.Number || !number.TryGetDecimal(out var parsed) || parsed <= 0)
            {
                return Error("invalid_value");
            }

            value = parsed;
        }

        var (name, description) = (Text(input, "name"), Text(input, "description"));
        if (target is null && day is null && value is null && name is null && description is null)
        {
            return Error("nothing_to_change");
        }

        // a second proposal for a movement replaces the first
        _proposals.RemoveAll(p => p.MovementId == movementId);
        if (_proposals.Count == MaxProposals)
        {
            return Error("too_many_changes");
        }

        _proposals.Add(new AssistantChangeOutput(movementId, movement.Name,
            Day(movement.Date), movement.Value, movement.SubCategory?.Name,
            name, description, value, day, target is null ? null : Guid.Parse(target.Id), target?.Name,
            Text(input, "apply_to") is "following" or "all" ? Text(input, "apply_to")! : "this"));
        return Serialize(new { proposed = true, waitingFor = "the person's confirmation" });
    }

    private static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
