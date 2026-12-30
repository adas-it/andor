using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Ai;

namespace Andor.Accounts.Application.Ai.Documents;

/// <summary>
/// The items of a purchase that are not what the store mainly sells. The model only points at them; this code separates
/// them when the account has a rule for their group, or decides whether they are worth a question.
/// </summary>
public static class OddItems
{
    /// <summary>Below this, or below this part of the purchase, nobody is asked.</summary>
    public const decimal MinValue = 5m;
    public const decimal MinShare = 0.2m;

    /// <summary>The "gifts" category of the default list, whatever the account calls it.</summary>
    public static readonly Guid Gifts = new("507dc46d-1180-4b91-b49e-3c5c9b771468");

    private static readonly string[] GiftNames = ["gifts", "gift", "presentes", "presente", "prendas", "regalos", "regalo"];

    /// <summary>Nobody wraps pet food or medicine: those are only asked about to go to their own category.</summary>
    private static readonly string[] Giftable = [ItemGroups.Cosmetics, ItemGroups.Toys, ItemGroups.Clothing, ItemGroups.Electronics];

    private sealed record Item(string Label, string Group, Guid? SubCategoryId, decimal Amount);

    private sealed record Move(DocumentRule Rule, Guid SubCategoryId, decimal Amount);

    private static List<Item> Of(ProposedMovement proposal)
        => [.. (proposal.OddItems ?? [])
            .Where(i => i.Amount > 0 && !string.IsNullOrWhiteSpace(i.Label) && i.Group is not null && ItemGroups.All.Contains(i.Group))
            .Select(i => new Item(i.Label!.Trim(), i.Group!, Guid.TryParse(i.SubCategoryId, out var id) ? id : null, DocumentRules.Cents(i.Amount)))];

    /// <summary>
    /// Only a plain purchase: with a store balance, several payment methods or installments, how much of each was paid for
    /// the items is not known; and one already split keeps its lines.
    /// </summary>
    private static bool CanSeparate(ProposedMovement proposal)
        => !DocumentRules.IsIncome(proposal) && proposal.Amount > 0 && proposal.Lines is not { Count: > 0 } &&
           proposal.Discount is not { Amount: > 0 } && proposal.Payments is not { Count: > 0 } && proposal.InstallmentPlan is not { Count: > 0 } &&
           !string.Equals(proposal.DocumentType, DocumentContents.Payslip, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Takes the items of the groups with a rule to their category. A group whose rule has no category is just not asked
    /// about; one whose category is gone is asked about again.
    /// </summary>
    internal static ProposedMovement WithRules(ProposedMovement proposal, IReadOnlyList<DocumentRule> rules, ExtractionContext context,
        List<AppliedRuleOutput> applied)
    {
        var items = Of(proposal);
        if (items.Count == 0 || !CanSeparate(proposal))
        {
            return proposal;
        }

        var moves = new List<Move>();
        var settled = new HashSet<string>();
        foreach (var rule in rules.Where(r => r.Kind == DocumentRuleKinds.ItemGroup))
        {
            var parameters = DocumentRuleParams.Of(rule);
            var amount = items.Where(i => i.Group == parameters.Match).Sum(i => i.Amount);
            var sub = DocumentRules.SubCategory(context, parameters.SubCategoryId, income: false);
            if (amount == 0 || (parameters.SubCategoryId is not null && sub is null) || !settled.Add(parameters.Match!))
            {
                continue;
            }

            if (sub is not null)
            {
                moves.Add(new Move(rule, sub.Id, amount));
            }
        }

        if (settled.Count > 0)
        {
            proposal = proposal with { OddItems = [.. proposal.OddItems!.Where(i => i.Group is null || !settled.Contains(i.Group))] };
        }

        return Separate(proposal, moves, context, applied);
    }

    /// <summary>The proposal as it was when nothing would change, or when what is left has no category to go to.</summary>
    private static ProposedMovement Separate(ProposedMovement proposal, List<Move> moves, ExtractionContext context, List<AppliedRuleOutput> applied)
    {
        var total = DocumentRules.Cents(proposal.Amount!.Value);
        var rest = total - moves.Sum(m => m.Amount);
        var main = Guid.TryParse(proposal.SubCategoryId, out var id) ? DocumentRules.SubCategory(context, id, income: false)?.Id : null;
        var sure = proposal.Confidence?.Category is null or >= MovementDraftBuilder.MinConfidence;
        if (moves.TrueForAll(m => m.SubCategoryId == main) || (rest > DocumentContents.Rounding && (main is null || !sure)))
        {
            return proposal;
        }

        // no labels: the draft is kept in plain text and the items say a lot about a family
        var groups = moves.Select(m => (m.SubCategoryId, m.Amount))
            .Concat(rest > DocumentContents.Rounding ? [(SubCategoryId: main!.Value, Amount: rest)] : [])
            .GroupBy(m => m.SubCategoryId)
            .Select(g => new ProposedLine { SubCategoryId = g.Key.ToString(), Amount = g.Sum(m => m.Amount) })
            .OrderByDescending(l => l.Amount)
            .ToList();
        if (DocumentRules.InGroups(proposal, total, groups) is not { } separated)
        {
            return proposal;
        }

        applied.AddRange(moves.Where(m => m.SubCategoryId != main).Select(m => DocumentRules.Output(m.Rule)));
        return separated;
    }

    /// <summary>At most one question per document, about the group that cost the most, and only when an answer changes the category.</summary>
    public static DraftQuestionOutput? Question(ProposedMovement proposal, MovementDraftOutput draft, ExtractionContext context)
    {
        if (draft.Value is not { } value || !CanSeparate(proposal))
        {
            return null;
        }

        ContextSubCategory? Usable(ContextSubCategory? sub)
            => sub is not null && (draft.Date is not { } date || ValidityPeriod.Covers(sub.ValidFrom, sub.ValidTo, date)) ? sub : null;

        var gift = Usable(GiftCategory(context));
        var current = Guid.TryParse(draft.SubCategory?.Id, out var id) ? id : (Guid?)null;
        if (gift is not null && gift.Id == current)
        {
            return null;
        }

        return Of(proposal)
            .GroupBy(i => i.Group)
            .Select(g =>
            {
                var items = g.OrderByDescending(i => i.Amount).ToList();
                var own = items.Select(i => Usable(DocumentRules.SubCategory(context, i.SubCategoryId, income: false)))
                    .FirstOrDefault(s => s is not null && s.Id != gift?.Id);
                return (Group: g.Key, Items: items, Value: items.Sum(i => i.Amount), Own: own, Gift: Giftable.Contains(g.Key) ? gift : null);
            })
            .Where(g => g.Value >= MinValue && g.Value >= value * MinShare && g.Value <= value + DocumentContents.Rounding)
            .Where(g => g.Gift is not null || (g.Own is not null && g.Own.Id != current))
            .OrderByDescending(g => g.Value)
            .Select(g => new DraftQuestionOutput(g.Group, Math.Min(g.Value, value),
                [.. g.Items.Select(i => new DraftQuestionItemOutput(i.Label, i.Amount))],
                g.Own is null ? null : MovementDraftBuilder.Output(g.Own), g.Gift is null ? null : MovementDraftBuilder.Output(g.Gift)))
            .FirstOrDefault();
    }

    private static ContextSubCategory? GiftCategory(ExtractionContext context)
        => DocumentRules.SubCategory(context, Gifts, income: false)
           ?? context.SubCategories.FirstOrDefault(s => s.Type == "expense" && GiftNames.Contains(s.Name.Trim(), StringComparer.OrdinalIgnoreCase));
}
