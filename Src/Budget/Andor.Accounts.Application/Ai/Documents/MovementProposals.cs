using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Application.Ai.Documents;

/// <summary>What the person (or the model for them) chose for the movement, over what the document and the history say.</summary>
public sealed record MovementChoices
{
    public Guid? SubCategoryId { get; init; }
    public Guid? PaymentMethodId { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    public DateOnly? Date { get; init; }

    /// <summary>The subcategory of a part of the bill or an item of the payslip, by its label.</summary>
    public IReadOnlyList<MovementLineChoice> Lines { get; init; } = [];
    public IReadOnlyList<Guid> IgnoreRuleIds { get; init; } = [];
}

public sealed record MovementLineChoice(string Label, Guid SubCategoryId);

/// <summary>The proposal as it is kept in the reading, to be saved exactly as the person saw it.</summary>
public sealed record StoredProposal(MovementDraftOutput Draft, MovementChoices Choices);

/// <summary>
/// Turns a document already read into the movements to save: the choices, then the rules of the account, then what the
/// account did before with the same name. The same builder as the import checks the result.
/// </summary>
public static class MovementProposals
{
    /// <summary>What is still missing to save: <c>value</c>, <c>date</c>, <c>name</c>, <c>subcategory</c>, <c>payment_method</c>,
    /// <c>withheld_payment_method</c>, <c>currency</c>.</summary>
    public sealed record Result(MovementDraftBuilder.Result Built, DocumentRules.Result Ruled, IReadOnlyList<string> Missing,
        IReadOnlyList<string> LinesWithoutSubCategory);

    public static Result Build(DocumentContent content, MovementChoices choices, IReadOnlyList<DocumentRule> rules, ExtractionContext context)
    {
        var ruled = DocumentRules.Apply(content.IsPayslip() ? Payslip(content, choices, context) : Bill(content, choices, context), rules,
            choices.IgnoreRuleIds, context);
        if (!content.IsPayslip() && ruled.Proposal.Lines?.Exists(l => l.SubCategoryId is null) == true)
        {
            // neither a rule nor the person split it: one movement with one category
            ruled = ruled with { Proposal = ruled.Proposal with { Lines = null } };
        }

        var built = MovementDraftBuilder.Build(ruled, context);
        if (built.Draft.Date is { } date && DateOnly.FromDateTime(date) > context.Today)
        {
            built = built with { Draft = built.Draft with { Status = "planned" } };
        }

        var draft = built.Draft;

        var unclassified = (draft.Lines ?? []).Where(l => l.SubCategory is null).Select(l => l.Label ?? string.Empty)
            .Concat((draft.Withholdings ?? []).Where(w => w.SubCategory is null).Select(w => w.Label))
            .ToList();
        var missing = new List<string>();
        void Need(bool absent, string what)
        {
            if (absent)
            {
                missing.Add(what);
            }
        }

        Need(draft.Value is null, "value");
        Need(draft.Date is null, "date");
        Need(string.IsNullOrWhiteSpace(draft.Name), "name");
        Need(unclassified.Count > 0 || (draft.SubCategory is null && draft.Lines is not { Count: > 0 }), "subcategory");
        Need(draft.PaymentMethod is null, "payment_method");
        Need(draft.Withholdings is { Count: > 0 } && draft.WithholdingPaymentMethod is null, "withheld_payment_method");
        Need(built.WarningCodes.Contains(MovementDraftBuilder.Warnings.CurrencyMismatch), "currency");
        return new Result(built, ruled, missing, unclassified);
    }

    private static KnownMerchant? KnownAs(ExtractionContext context, string? name)
        => context.KnownMerchants.FirstOrDefault(k => DocumentNames.SameSupplier(k.Name, name));

    private static string? Text(Guid? id) => id?.ToString();

    private static ProposedMovement Header(DocumentContent content, MovementChoices choices, ExtractionContext context)
    {
        var known = KnownAs(context, content.Issuer.Name);
        var card = content.Payment.Last4.Length == 4 ? context.PaymentMethods.FirstOrDefault(m => m.Last4 == content.Payment.Last4) : null;
        var details = string.Join(" · ", content.Numbers.Take(3).Append(content.Period).Where(t => t.Length > 0));
        var proposal = new ProposedMovement
        {
            DocumentType = content.DocumentType,
            Name = string.IsNullOrWhiteSpace(choices.Name) ? content.Issuer.Name : choices.Name,
            IssuerTaxId = content.Issuer.TaxId,
            Currency = content.Currency,
            Description = choices.Description ?? (details.Length == 0 ? null : details),
            IssueDate = content.IssueDate,
            DueDate = content.DueDate,
            PaidDate = content.PaidDate,
            PaymentMethodId = Text(choices.PaymentMethodId ?? card?.Id ?? known?.PaymentMethodId),
            SubCategoryId = Text(choices.SubCategoryId ?? known?.SubCategoryId),
        };
        if (choices.Date is not { } date)
        {
            return proposal;
        }

        // the date the person said is the date of the movement: planned when it is still to come
        var day = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return date > context.Today
            ? proposal with { DocumentType = content.IsPayslip() ? content.DocumentType : "invoice", IssueDate = day, DueDate = day, PaidDate = null }
            : proposal with { IssueDate = day, DueDate = null, PaidDate = day };
    }

    /// <summary>
    /// The parts of a bill are lines only when each has a category: the person chose them, or a rule gives them (the rules
    /// see the parts even without one).
    /// </summary>
    private static ProposedMovement Bill(DocumentContent content, MovementChoices choices, ExtractionContext context)
    {
        var header = Header(content, choices, context) with { Type = "expense", Amount = content.Total };
        return content.Parts.Count == 0
            ? header
            : header with
            {
                Lines = [.. content.Parts.Select(p => new ProposedLine
                {
                    Label = p.Label,
                    Service = p.Service,
                    Amount = p.Amount,
                    SubCategoryId = Text(LineChoice(choices.Lines, p.Label)),
                })],
            };
    }

    private static Guid? LineChoice(IEnumerable<MovementLineChoice> choices, string label)
        => (choices.FirstOrDefault(l => DocumentNames.Words(l.Label).SetEquals(DocumentNames.Words(label)))
            ?? choices.FirstOrDefault(l => DocumentNames.Covers(l.Label, label)))?.SubCategoryId;

    /// <summary>
    /// The gross pay with its items and each deduction. A line with the opposite sign (a correction) changes side: money
    /// taken back from the pay is a deduction, a deduction given back is income.
    /// </summary>
    private static ProposedMovement Payslip(DocumentContent content, MovementChoices choices, ExtractionContext context)
    {
        // an income and a deduction may have the same name: only a category of the right type counts, chosen or known
        bool Fits(Guid? id, string type) => context.SubCategories.Any(s => s.Id == id && s.Type == type);
        Guid? SubOf(string label, string type) => LineChoice(choices.Lines.Where(l => Fits(l.SubCategoryId, type)), label) ??
            (KnownAs(context, label)?.SubCategoryId is { } known && Fits(known, type) ? known : null);
        var (earnings, deductions) = (content.Payslip.Earnings, content.Payslip.Deductions);
        var income = earnings.Where(e => e.Amount > 0).Concat(deductions.Where(d => d.Amount < 0).Select(d => d with { Amount = -d.Amount })).ToList();
        var withheld = deductions.Where(d => d.Amount > 0).Concat(earnings.Where(e => e.Amount < 0).Select(e => e with { Amount = -e.Amount })).ToList();

        var header = Header(content, choices, context) with
        {
            Type = "income",
            Amount = income.Sum(i => i.Amount),
            NetAmount = content.Payslip.Net,
            Withholdings = [.. withheld.Select(w => new ProposedWithholding { Label = w.Label, Amount = w.Amount, SubCategoryId = Text(SubOf(w.Label, "expense")) })],
        };
        return income.Count == 1
            ? header with { SubCategoryId = Text(choices.SubCategoryId ?? SubOf(income[0].Label, "income")) ?? header.SubCategoryId }
            : header with
            {
                Lines = [.. income.Select(i => new ProposedLine { Label = i.Label, Amount = i.Amount, SubCategoryId = Text(SubOf(i.Label, "income") ?? choices.SubCategoryId) })],
            };
    }

    /// <summary>
    /// The movements of a complete draft: one, or a payslip (the gross first, then one expense per deduction, as the review
    /// of the app saves it).
    /// </summary>
    public static IReadOnlyList<MovementData> Rows(MovementDraftOutput draft)
    {
        var date = draft.Date!.Value;
        var status = draft.Status == "planned" ? MovementStatus.Expected : MovementStatus.Accomplished;
        var main = new MovementData(date, draft.Name, draft.Description, draft.Value!.Value, status,
            draft.SubCategory is { } sub ? SubCategoryId.Load(Guid.Parse(sub.Id)) : null,
            draft.Lines is { Count: > 0 } lines
                ? [.. lines.Select(l => new MovementLineData(SubCategoryId.Load(Guid.Parse(l.SubCategory!.Id)), l.Value, l.Label))]
                : null,
            PaymentMethodId.Load(Guid.Parse(draft.PaymentMethod!.Id)),
            draft.Invoice is { } invoice ? new InvoicePeriod.Invoice(invoice.Year, invoice.Month) : null);
        return
        [
            main,
            .. (draft.Withholdings ?? []).Select(w => new MovementData(date, w.Label, draft.Name, w.Value, status,
                SubCategoryId.Load(Guid.Parse(w.SubCategory!.Id)), null,
                PaymentMethodId.Load(Guid.Parse(draft.WithholdingPaymentMethod!.Id)))),
        ];
    }
}
