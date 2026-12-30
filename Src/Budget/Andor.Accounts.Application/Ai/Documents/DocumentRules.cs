using System.Text.Json;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai.Documents;

/// <summary>What a kind of rule needs, kept as JSON in the rule.</summary>
public sealed record DocumentRuleParams
{
    public Guid? SubCategoryId { get; init; }
    public IReadOnlyList<DocumentRulePart> Parts { get; init; } = [];
    public string? Match { get; init; }
    public string? Name { get; init; }
    public Guid? PaymentMethodId { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, DocumentContents.Json);

    public static DocumentRuleParams Of(DocumentRule rule)
        => JsonSerializer.Deserialize<DocumentRuleParams>(rule.ParamsJson, DocumentContents.Json) ?? new DocumentRuleParams();
}

/// <summary>
/// The rules of the account over what was read from a document. It is code, not the model: the same rule gives the same
/// result in the import, in Larito's chat and through the MCP connector, and a changed rule needs no new reading.
/// </summary>
public static class DocumentRules
{
    /// <param name="Rules">The rules that changed or decided something.</param>
    /// <param name="IgnoredDeductions">Deductions of the payslip left out by a rule: the printed net does not have them.</param>
    /// <param name="SplitMissing">There is a rule to split this supplier, but the parts read do not allow it.</param>
    public sealed record Result(ProposedMovement Proposal, IReadOnlyList<AppliedRuleOutput> Rules, decimal IgnoredDeductions, bool SplitMissing);

    public static AppliedRuleOutput Output(DocumentRule rule)
        => new(rule.Id, rule.Kind, rule.Supplier.Length == 0 ? null : rule.Supplier, DocumentRuleParams.Of(rule).Match);

    /// <summary>
    /// The rules for a document, the ones of its supplier before the general ones. The tax number recognizes the supplier
    /// even when the name changed; otherwise the name does.
    /// </summary>
    public static IReadOnlyList<DocumentRule> For(IReadOnlyList<DocumentRule> rules, string? supplier, string? taxId, bool payslip)
        => [.. rules
            .Where(r => r.DocumentType == DocumentContents.Payslip == payslip)
            .Where(r => (r.Supplier.Length == 0 && r.SupplierTaxId.Length == 0) || DocumentNames.SameTaxId(r.SupplierTaxId, taxId) ||
                        DocumentNames.SameSupplier(r.Supplier, supplier))
            .OrderByDescending(r => DocumentNames.SameTaxId(r.SupplierTaxId, taxId))
            .ThenByDescending(r => r.Supplier.Length > 0)
            .ThenByDescending(r => r.UpdatedAt)];

    public static Result Apply(ProposedMovement proposal, IReadOnlyList<DocumentRule> rules, IReadOnlyCollection<Guid> ignored,
        ExtractionContext context)
    {
        var payslip = string.Equals(proposal.DocumentType, DocumentContents.Payslip, StringComparison.OrdinalIgnoreCase);
        var active = For(rules, proposal.Name, proposal.IssuerTaxId, payslip).Where(r => !ignored.Contains(r.Id)).ToList();
        var applied = new List<AppliedRuleOutput>();
        var splitMissing = false;

        if (active.Find(r => r.Kind == DocumentRuleKinds.Defaults) is { } defaults &&
            WithDefaults(proposal, DocumentRuleParams.Of(defaults), context, payslip) is { } withDefaults)
        {
            proposal = withDefaults;
            applied.Add(Output(defaults));
        }

        if (!payslip && active.Find(r => r.Kind is DocumentRuleKinds.SingleLine or DocumentRuleKinds.SplitByService) is { } shape)
        {
            var parameters = DocumentRuleParams.Of(shape);
            var shaped = shape.Kind == DocumentRuleKinds.SingleLine ? AsOne(proposal, parameters, context) : Split(proposal, parameters, context);
            if (shaped is not null)
            {
                proposal = shaped;
                applied.Add(Output(shape));
            }

            splitMissing = shaped is null;
            // the person already decided how this supplier goes, whatever it sold
            proposal = proposal with { OddItems = null };
        }

        proposal = OddItems.WithRules(proposal, active, context, applied);

        var ignoredDeductions = 0m;
        foreach (var rule in active.Where(r => payslip && r.Kind == DocumentRuleKinds.IgnoreItem))
        {
            var match = DocumentRuleParams.Of(rule).Match;
            var left = (proposal.Withholdings ?? []).Where(w => !DocumentNames.Covers(match, w.Label)).ToList();
            var amount = (proposal.Withholdings ?? []).Sum(w => Cents(w.Amount)) - left.Sum(w => Cents(w.Amount));
            if (amount != 0)
            {
                proposal = proposal with { Withholdings = left };
                ignoredDeductions += amount;
                applied.Add(Output(rule));
            }
        }

        return new Result(proposal, applied, ignoredDeductions, splitMissing);
    }

    internal static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    internal static ContextSubCategory? SubCategory(ExtractionContext context, Guid? id, bool income)
        => context.SubCategories.FirstOrDefault(s => s.Id == id && s.Type == (income ? "income" : "expense"));

    internal static bool IsIncome(ProposedMovement proposal)
        => string.Equals(proposal.Type, "income", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the person set is certain, whatever the model thought of its own answer.</summary>
    private static ProposedConfidence Sure(ProposedMovement proposal, bool category = false, bool name = false, bool method = false)
    {
        var confidence = proposal.Confidence ?? new ProposedConfidence();
        return confidence with
        {
            Category = category ? 1 : confidence.Category,
            Name = name ? 1 : confidence.Name,
            PaymentMethod = method ? 1 : confidence.PaymentMethod,
        };
    }

    /// <summary>Null when nothing of the rule can be used any more (a category or a method that is gone).</summary>
    private static ProposedMovement? WithDefaults(ProposedMovement proposal, DocumentRuleParams rule, ExtractionContext context, bool payslip)
    {
        var sub = SubCategory(context, rule.SubCategoryId, payslip || IsIncome(proposal));
        var method = context.PaymentMethods.FirstOrDefault(m => m.Id == rule.PaymentMethodId);
        if (sub is null && method is null && string.IsNullOrWhiteSpace(rule.Name))
        {
            return null;
        }

        return proposal with
        {
            Name = string.IsNullOrWhiteSpace(rule.Name) ? proposal.Name : rule.Name,
            SubCategoryId = sub?.Id.ToString() ?? proposal.SubCategoryId,
            // one category for the supplier: the items of a payslip keep theirs
            Lines = sub is null || payslip ? proposal.Lines : null,
            PaymentMethodId = method?.Id.ToString() ?? proposal.PaymentMethodId,
            Payments = method is null ? proposal.Payments : null,
            Confidence = Sure(proposal, sub is not null, !string.IsNullOrWhiteSpace(rule.Name), method is not null),
        };
    }

    private static ProposedMovement AsOne(ProposedMovement proposal, DocumentRuleParams rule, ExtractionContext context)
    {
        var sub = SubCategory(context, rule.SubCategoryId, IsIncome(proposal));
        return proposal with
        {
            Lines = null,
            SubCategoryId = sub?.Id.ToString() ?? proposal.SubCategoryId ??
                            proposal.Lines?.OrderByDescending(l => l.Amount).Select(l => l.SubCategoryId).FirstOrDefault(id => id is not null),
            Confidence = Sure(proposal, sub is not null),
        };
    }

    /// <summary>
    /// Each part of the document goes to the category the rule gives it, parts of the same category together. Null (the
    /// rule is not applied) when the document has a part the rule does not know or the parts do not add up to the total.
    /// </summary>
    private static ProposedMovement? Split(ProposedMovement proposal, DocumentRuleParams rule, ExtractionContext context)
    {
        if (proposal.Lines is not { Count: > 0 } lines || proposal.Amount is not { } amount)
        {
            return null;
        }

        var resolved = lines.Select(line => (Line: line, Sub: SubCategory(context, PartOf(rule, line)?.SubCategoryId, IsIncome(proposal)))).ToList();
        if (resolved.Exists(r => r.Sub is null))
        {
            return null;
        }

        var groups = resolved.GroupBy(r => r.Sub!.Id)
            .Select(g => new ProposedLine
            {
                Label = string.Join(" + ", g.Select(r => r.Line.Label).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct()),
                SubCategoryId = g.Key.ToString(),
                Amount = g.Sum(r => Cents(r.Line.Amount)),
            })
            .ToList();
        return InGroups(proposal, amount, groups);
    }

    /// <summary>One line per category, or just the category when there is one. Null when they do not add up to the total.</summary>
    internal static ProposedMovement? InGroups(ProposedMovement proposal, decimal amount, List<ProposedLine> groups)
    {
        var difference = Cents(amount) - groups.Sum(g => g.Amount);
        if (Math.Abs(difference) > DocumentContents.Rounding)
        {
            return null;
        }

        // the cents of rounding go to the largest part
        var largest = groups.IndexOf(groups.MaxBy(g => g.Amount)!);
        groups[largest] = groups[largest] with { Amount = groups[largest].Amount + difference };
        var split = proposal with { Confidence = Sure(proposal, category: true), Payments = null };
        return groups.Count == 1
            ? split with { Lines = null, SubCategoryId = groups[0].SubCategoryId }
            : split with { Lines = groups, SubCategoryId = null };
    }

    /// <summary>By the service first (a rule for "Energia" is for the electricity of any bill), then by the words printed.</summary>
    private static DocumentRulePart? PartOf(DocumentRuleParams rule, ProposedLine line)
    {
        var service = line.Service is null or DocumentServices.Other ? DocumentServices.Of(line.Label) : line.Service;
        return rule.Parts.FirstOrDefault(p => service is not null && DocumentServices.Of(p.Match) == service)
               ?? rule.Parts.FirstOrDefault(p => DocumentNames.Covers(p.Match, line.Label));
    }
}
