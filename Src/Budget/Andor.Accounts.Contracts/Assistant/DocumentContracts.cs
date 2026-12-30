using System.ComponentModel;
using Andor.Accounts.Contracts.FinancialMovements.Response;

namespace Andor.Accounts.Contracts.Assistant;

/// <summary>
/// What a financial document says, read once: Larito and Claude work from it instead of the file. Every value is as
/// printed; an absent text is empty and an absent list is empty.
/// </summary>
public sealed record DocumentContent
{
    [Description("invoice, receipt, payment_proof, payslip, statement or other.")]
    public string DocumentType { get; init; } = "other";

    [Description("Who issued the document, never the customer.")]
    public DocumentIssuer Issuer { get; init; } = new();

    [Description("Numbers that identify the document (invoice number).")]
    public IReadOnlyList<string> Numbers { get; init; } = [];

    [Description("ISO code, e.g. EUR.")]
    public string Currency { get; init; } = string.Empty;

    [Description("yyyy-MM-dd, empty when absent.")]
    public string IssueDate { get; init; } = string.Empty;

    [Description("yyyy-MM-dd, the due or direct debit date; empty when absent.")]
    public string DueDate { get; init; } = string.Empty;

    [Description("yyyy-MM-dd, only when the document proves it was paid.")]
    public string PaidDate { get; init; } = string.Empty;

    [Description("The period it refers to, as yyyy-MM or as printed.")]
    public string Period { get; init; } = string.Empty;

    [Description("The total to pay or paid; the gross pay of a payslip.")]
    public decimal Total { get; init; }

    public DocumentPayment Payment { get; init; } = new();

    [Description("One per service when the document charges more than one: the whole cost of each (net, plus its own taxes and fees). They add up to the total.")]
    public IReadOnlyList<DocumentPart> Parts { get; init; } = [];

    [Description("Only for a payslip.")]
    public DocumentPayslip Payslip { get; init; } = new();

    [Description("Other useful facts of the document (consumption, unit price, contract), up to 40.")]
    public IReadOnlyList<DocumentFact> Facts { get; init; } = [];
}

public sealed record DocumentIssuer
{
    public string Name { get; init; } = string.Empty;

    [Description("Tax number of the issuer (NIF, CNPJ, VAT).")]
    public string TaxId { get; init; } = string.Empty;
}

public sealed record DocumentPayment
{
    [Description("How it is or was paid, as printed (direct debit, card, Multibanco reference).")]
    public string Method { get; init; } = string.Empty;

    [Description("Last 4 digits of the card, when printed.")]
    public string Last4 { get; init; } = string.Empty;
}

public sealed record DocumentPart
{
    public string Label { get; init; } = string.Empty;

    [Description("electricity, natural_gas, water, sewage, waste, internet, tv, phone, mobile, insurance or other.")]
    public string Service { get; init; } = "other";

    [Description("Before taxes and fees.")]
    public decimal Net { get; init; }

    [Description("Its taxes and fees.")]
    public decimal Taxes { get; init; }

    [Description("What this service costs in all: net plus taxes.")]
    public decimal Amount { get; init; }
}

public sealed record DocumentPayslip
{
    [Description("Every credit line, allowances included. A correction that takes money back is negative.")]
    public IReadOnlyList<DocumentItem> Earnings { get; init; } = [];

    [Description("Every deduction line, as positive amounts. One given back is negative.")]
    public IReadOnlyList<DocumentItem> Deductions { get; init; } = [];

    [Description("The net pay printed: earnings minus deductions.")]
    public decimal Net { get; init; }
}

public sealed record DocumentItem
{
    public string Label { get; init; } = string.Empty;
    public decimal Amount { get; init; }
}

public sealed record DocumentFact
{
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

/// <summary>
/// A document already read. <c>Warnings</c>: <c>parts_mismatch</c> (the parts did not add up and were left out) or
/// <c>payslip_mismatch</c>. <c>Rules</c>: the rules of the account for this document.
/// </summary>
public record DocumentReadingOutput(
    Guid Id,
    string FileName,
    string DocumentType,
    string Issuer,
    decimal Total,
    string Currency,
    DateTime ExpiresAt,
    bool FromCache,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<AppliedRuleOutput> Rules);

/// <summary>A rule as the screens name it. <c>Kind</c>: single_line | split_by_service | ignore_item | defaults | note | item_group.</summary>
public record AppliedRuleOutput(Guid Id, string Kind, string? Supplier, string? Match);

/// <summary>
/// Movements Larito proposes from a document; nothing is saved until the person confirms <c>ProposalId</c>.
/// <c>Movements</c>: how many it saves. <c>Duplicates</c>: movements that look like the same one.
/// </summary>
public record MovementProposalOutput(
    Guid ReadingId,
    Guid ProposalId,
    string FileName,
    MovementDraftOutput Draft,
    int Movements,
    IReadOnlyList<AppliedRuleOutput> AppliedRules,
    IReadOnlyList<Guid> IgnoredRuleIds,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<MovementDuplicateOutput> Duplicates);

public record MovementDuplicateOutput(Guid Id, string Name, string Date, decimal Value);

/// <summary>Body of <c>POST .../assistant/documents/{readingId}/proposal</c>: the same proposal without some rules.</summary>
public record MovementProposalInput(IReadOnlyList<Guid>? IgnoreRuleIds);

/// <summary>Body of <c>POST .../assistant/documents/{readingId}/movements</c>.</summary>
public record ConfirmMovementProposalInput(Guid ProposalId);

/// <summary>Part of a split: what the document calls it and the subcategory it goes to.</summary>
public record DocumentRulePart(string Match, Guid SubCategoryId);

/// <summary>
/// A rule to keep. <c>DocumentType</c>: <c>payslip</c> or empty (any other document). Which fields count depends on
/// <c>Kind</c>: single_line (<c>SubCategoryId</c>, optional), split_by_service (<c>Parts</c>), ignore_item (<c>Match</c>),
/// defaults (<c>Name</c>, <c>SubCategoryId</c>, <c>PaymentMethodId</c>), note (<c>Text</c>), item_group (<c>Match</c> =
/// cosmetics | toys | clothing | medicine | pets | electronics, and <c>SubCategoryId</c>; without it, Larito does not ask).
/// </summary>
public record DocumentRuleInput
{
    public string? Kind { get; init; }
    public string? Supplier { get; init; }
    public string? SupplierTaxId { get; init; }
    public string? DocumentType { get; init; }
    public string? Text { get; init; }
    public Guid? SubCategoryId { get; init; }
    public IReadOnlyList<DocumentRulePart>? Parts { get; init; }
    public string? Match { get; init; }
    public string? Name { get; init; }
    public Guid? PaymentMethodId { get; init; }
}

public record DocumentRulePartOutput(string Match, Guid SubCategoryId, string? SubCategory);

public record DocumentRuleOutput(
    Guid Id,
    string Kind,
    string Supplier,
    string SupplierTaxId,
    string DocumentType,
    string Text,
    Guid? SubCategoryId,
    string? SubCategory,
    IReadOnlyList<DocumentRulePartOutput> Parts,
    string? Match,
    string? Name,
    Guid? PaymentMethodId,
    string? PaymentMethod,
    string? CreatedBy,
    DateTime UpdatedAt);

/// <summary>A rule Larito proposes to keep: <c>Rule</c> is what is sent to save it, <c>Preview</c> has the names.</summary>
public record AssistantRuleProposalOutput(DocumentRuleInput Rule, DocumentRuleOutput Preview);

/// <summary>The kept reading lacks what was asked: the app may offer to read the file again for <c>Question</c>.</summary>
public record AssistantRereadOutput(Guid ReadingId, string Question);
