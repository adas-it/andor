using System.Globalization;
using System.Text.Json;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai.Assistant;

/// <summary>What the person may do with a document in the chat, and the document of the conversation (null without one).</summary>
public sealed record AssistantDocuments(DocumentReading? Reading, bool CanCreate, bool CanEdit);

/// <summary>
/// Larito's tools around documents: proposing the movements of the one already read, proposing a rule for the account and
/// asking for a detail the reading does not have. None of them writes a movement or a rule: each leaves a proposal the
/// person confirms in the app.
/// </summary>
public sealed class DocumentAssistantTools(
    AccountId accountId,
    AssistantDocuments documents,
    IDocumentReadingsService readings,
    IDocumentRulesService rules,
    IAccountPaymentMethodQueriesService paymentMethods) : IAssistantToolbox
{
    public const string ListRules = "list_rules";
    public const string ListPaymentMethods = "list_payment_methods";
    public const string ProposeRule = "propose_rule";
    public const string ProposeNewMovement = "propose_new_movement";
    public const string ReadAgain = "read_document_again";
    private const int MaxRules = 5;
    private const int MaxLines = 80;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly List<AssistantRuleProposalOutput> _rules = [];

    public IReadOnlyList<AssistantRuleProposalOutput> Rules => _rules;

    public MovementProposalOutput? NewMovement { get; private set; }

    public AssistantRereadOutput? Reread { get; private set; }

    private static JsonElement Schema(object value) => JsonSerializer.SerializeToElement(value);

    private static JsonElement TextOf(string description) => Schema(new { type = "string", description });

    private static readonly AssistantToolSpec ListRulesSpec = new(ListRules,
        "The rules the account keeps about its documents (your memory): who they are for and what they do.",
        new Dictionary<string, JsonElement>(), []);

    private static readonly AssistantToolSpec ListPaymentMethodsSpec = new(ListPaymentMethods,
        "The payment methods in use in the account, with their ids.", new Dictionary<string, JsonElement>(), []);

    private static readonly AssistantToolSpec ProposeRuleSpec = new(ProposeRule,
        "Proposes a rule for the next documents: nothing is kept until the person presses Confirm under your answer. Only when " +
        "the person asked for it in their own message. Every member of the account shares the rules.",
        new Dictionary<string, JsonElement>
        {
            ["kind"] = Schema(new
            {
                type = "string",
                // a rule by group of items comes from the question of the import: the chat reads no items
                @enum = DocumentRuleKinds.All.Where(k => k != DocumentRuleKinds.ItemGroup),
                description = "single_line = the bill of a supplier is one movement with one category; split_by_service = its total is " +
                              "split by service (send parts); ignore_item = a deduction of the payslip is not recorded (send match); " +
                              "defaults = the name, category or payment method to use; note = anything else, in text, only for you to read.",
            }),
            ["supplier"] = TextOf("The supplier as the document prints it, short. Leave out for a payslip rule."),
            ["supplier_tax_id"] = TextOf("Its tax number, when the document read has it."),
            ["payslip"] = Schema(new { type = "boolean", description = "The rule is for payslips." }),
            ["subcategory_id"] = TextOf("From list_categories (single_line, optional; defaults)."),
            ["parts"] = Schema(new
            {
                type = "array",
                description = "split_by_service: each service and its subcategory.",
                items = new
                {
                    type = "object",
                    properties = new { match = new { type = "string", description = "The service, e.g. electricity." }, subcategory_id = new { type = "string" } },
                    required = new[] { "match", "subcategory_id" },
                },
            }),
            ["match"] = TextOf("ignore_item: the item as the payslip prints it."),
            ["name"] = TextOf("defaults: the name of the movement."),
            ["payment_method_id"] = TextOf("defaults: from list_payment_methods."),
            ["text"] = TextOf("The rule in the person's words, up to 300 characters."),
        }, ["kind"]);

    private static readonly AssistantToolSpec NewMovementSpec = new(ProposeNewMovement,
        "Proposes creating the movement (or the movements of a payslip) of the document already read: nothing is saved until the " +
        "person presses Confirm under your answer. The app fills it in from the document, the account's rules and what the account " +
        "did before; send only what the person said or what the answer says is missing. The answer lists movements that may be the " +
        "same one. Calling it again replaces the proposal.",
        new Dictionary<string, JsonElement>
        {
            ["subcategory_id"] = TextOf("From list_categories."),
            ["payment_method_id"] = TextOf("From list_payment_methods."),
            ["name"] = TextOf("Name of the movement."),
            ["date"] = TextOf("yyyy-MM-dd."),
            ["description"] = TextOf("Description."),
            ["lines"] = Schema(new
            {
                type = "array",
                description = "The subcategory of each part of the bill or item of the payslip, by the label in the document. For a bill, " +
                              "only when the person wants it split.",
                items = new
                {
                    type = "object",
                    properties = new { label = new { type = "string" }, subcategory_id = new { type = "string" } },
                    required = new[] { "label", "subcategory_id" },
                },
            }),
            ["ignore_rule_ids"] = Schema(new
            {
                type = "array",
                items = new { type = "string" },
                description = "Rules the person does not want this time.",
            }),
        }, []);

    private static readonly AssistantToolSpec ReadAgainSpec = new(ReadAgain,
        "When the person asks something about the document that the reading does not have: the app offers to read the file again for " +
        "it. It costs credits, so check the reading first.",
        new Dictionary<string, JsonElement> { ["question"] = TextOf("What to look for in the document.") }, ["question"]);

    public IReadOnlyList<AssistantToolSpec> Specs
    {
        get
        {
            List<AssistantToolSpec> specs = [ListRulesSpec];
            if (documents.CanEdit || documents.CanCreate)
            {
                specs.Add(ListPaymentMethodsSpec);
            }

            if (documents.CanEdit)
            {
                specs.Add(ProposeRuleSpec);
            }

            if (documents.Reading is not null)
            {
                if (documents.CanCreate)
                {
                    specs.Add(NewMovementSpec);
                }

                // a document Claude read never had its file here
                if (documents.Reading.Source == DocumentReadingSources.Larito)
                {
                    specs.Add(ReadAgainSpec);
                }
            }

            return specs;
        }
    }

    public async Task<string> RunAsync(string name, JsonElement input, CancellationToken cancellationToken)
        => Specs.All(s => s.Name != name)
            ? Error("unknown_tool")
            : name switch
            {
                ListRules => Serialize(await rules.ListAsync(accountId, cancellationToken)),
                ListPaymentMethods => await PaymentMethodsAsync(cancellationToken),
                ProposeRule => await ProposeRuleAsync(input, cancellationToken),
                ProposeNewMovement => await ProposeNewMovementAsync(documents.Reading!, input, cancellationToken),
                _ => AskToReadAgain(documents.Reading!, input),
            };

    private async Task<string> PaymentMethodsAsync(CancellationToken cancellationToken)
    {
        var all = (await paymentMethods.GetByAccountIdAndPaymentMethodAsync(
            new ListPaymentMethodsQuery { AccountId = accountId, Page = 0, PerPage = 1000 }, cancellationToken)).Data?.Items ?? [];
        return Serialize(all.Where(m => m is { IsActive: true, IsAvailable: true }).Select(m => new { paymentMethodId = m.Id, m.Name, m.Last4 }));
    }

    private async Task<string> ProposeRuleAsync(JsonElement input, CancellationToken cancellationToken)
    {
        var rule = new DocumentRuleInput
        {
            Kind = Text(input, "kind"),
            Supplier = Text(input, "supplier"),
            SupplierTaxId = Text(input, "supplier_tax_id"),
            DocumentType = input.TryGetProperty("payslip", out var payslip) && payslip.ValueKind == JsonValueKind.True ? DocumentContents.Payslip : null,
            Text = Text(input, "text"),
            SubCategoryId = Id(input, "subcategory_id"),
            Parts = [.. Objects(input, "parts").Select(p => new DocumentRulePart(Text(p, "match") ?? string.Empty, Id(p, "subcategory_id") ?? Guid.Empty))],
            Match = Text(input, "match"),
            Name = Text(input, "name"),
            PaymentMethodId = Id(input, "payment_method_id"),
        };
        var preview = await rules.PreviewAsync(accountId, rule, cancellationToken);
        if (preview.Data is not { } output)
        {
            return Serialize(new { error = "invalid_rule", reason = preview.Errors.FirstOrDefault()?.Message });
        }

        if (_rules.Count == MaxRules)
        {
            return Error("too_many_rules");
        }

        _rules.Add(new AssistantRuleProposalOutput(rule, output));
        return Serialize(new { proposed = true, waitingFor = "the person's confirmation" });
    }

    private async Task<string> ProposeNewMovementAsync(DocumentReading reading, JsonElement input, CancellationToken cancellationToken)
    {
        DateOnly? day = null;
        if (Text(input, "date") is { } date)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return Error("invalid_date");
            }

            day = parsed;
        }

        NewMovement = null;
        var proposal = await readings.ProposeAsync(accountId, reading, new MovementChoices
        {
            SubCategoryId = Id(input, "subcategory_id"),
            PaymentMethodId = Id(input, "payment_method_id"),
            Name = Text(input, "name"),
            Description = Text(input, "description"),
            Date = day,
            Lines = [.. Objects(input, "lines").Select(l => (Label: Text(l, "label"), Sub: Id(l, "subcategory_id")))
                .Where(l => l is { Label: not null, Sub: not null }).Select(l => new MovementLineChoice(l.Label!, l.Sub!.Value))],
            IgnoreRuleIds = Ids(input, "ignore_rule_ids"),
        }, cancellationToken);
        if (proposal.Output is not { } output)
        {
            return Missing(proposal);
        }

        NewMovement = output;
        return Serialize(new { proposed = true, waitingFor = "the person's confirmation", proposal = Summary(output) });
    }

    /// <summary>What a model gets when a proposal cannot be made yet.</summary>
    public static string Missing(MovementProposal proposal) => Serialize(new
    {
        proposed = false,
        missing = proposal.Missing,
        withoutSubcategory = proposal.LinesWithoutSubCategory,
    });

    /// <summary>A proposal for a model: what would be saved, without ids it does not need.</summary>
    public static object Summary(MovementProposalOutput output) => new
    {
        output.Movements,
        output.Draft.Kind,
        output.Draft.Name,
        output.Draft.Value,
        output.Draft.Currency,
        date = output.Draft.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        output.Draft.Status,
        subcategory = output.Draft.SubCategory?.Name,
        lines = output.Draft.Lines?.Select(l => new { l.Label, subcategory = l.SubCategory?.Name, l.Value }),
        deductions = output.Draft.Withholdings?.Select(w => new { w.Label, subcategory = w.SubCategory?.Name, w.Value }),
        paymentMethod = output.Draft.PaymentMethod?.Name,
        output.AppliedRules,
        output.Warnings,
        possibleDuplicates = output.Duplicates,
    };

    private string AskToReadAgain(DocumentReading reading, JsonElement input)
    {
        if (Text(input, "question") is not { } question)
        {
            return Error("missing_question");
        }

        Reread = new AssistantRereadOutput(reading.Id, question.Length > DocumentReadingsService.MaxQuestion
            ? question[..DocumentReadingsService.MaxQuestion]
            : question);
        return Serialize(new { offered = true, waitingFor = "the person to press the button that reads the file again" });
    }

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    private static string Error(string code) => Serialize(new { error = code });

    private static string? Text(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
           !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    /// <summary>An id the model wrote wrong is not dropped: it is one that does not exist, so what checks it refuses it.</summary>
    private static Guid? Id(JsonElement input, string name)
        => Text(input, name) is { } text ? Guid.TryParse(text, out var id) ? id : Guid.Empty : null;

    private static IEnumerable<JsonElement> Items(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Take(MaxLines)
            : [];

    private static IEnumerable<JsonElement> Objects(JsonElement input, string name)
        => Items(input, name).Where(i => i.ValueKind == JsonValueKind.Object);

    private static IReadOnlyList<Guid> Ids(JsonElement input, string name)
        => [.. Items(input, name).Select(i => i.ValueKind == JsonValueKind.String && Guid.TryParse(i.GetString(), out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).Distinct()];
}
