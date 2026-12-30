namespace Andor.Accounts.Contracts.FinancialMovements.Response;

/// <summary>Answer of <c>POST .../financial-movement/ai-draft</c>. The draft is never saved as a movement.</summary>
public record AiDraftOutput(
    string DraftId,
    string FileName,
    long SizeBytes,
    MovementDraftOutput Draft,
    IReadOnlyList<string> Warnings,
    AiUsageOutput Usage,
    bool FromCache)
{
    /// <summary>The rules of the account ("memória do Larito") this draft follows.</summary>
    public IReadOnlyList<Assistant.AppliedRuleOutput> AppliedRules { get; init; } = [];

    /// <summary>What Larito asks about the document; null when nothing looks out of place. Answering is optional.</summary>
    public DraftQuestionOutput? Question { get; init; }
}

/// <summary>
/// Items that do not look like the rest of the purchase, for the person to say whether they were a present. <c>Group</c>:
/// cosmetics | toys | clothing | medicine | pets | electronics (the app writes the question in the person's language).
/// <c>Value</c>: what they cost together. <c>SubCategory</c>: where they go when they are for the family;
/// <c>GiftSubCategory</c>: where they go as a present. Each is null when the account has no such category in use; medicine and
/// pets are never offered as a present.
/// </summary>
public record DraftQuestionOutput(
    string Group,
    decimal Value,
    IReadOnlyList<DraftQuestionItemOutput> Items,
    DraftSubCategoryOutput? SubCategory,
    DraftSubCategoryOutput? GiftSubCategory);

public record DraftQuestionItemOutput(string Label, decimal Value);

/// <summary>Body of <c>POST .../ai-draft/{draftId}/rebuild</c>: the rules to leave out this time.</summary>
public record AiDraftRebuildInput(IReadOnlyList<Guid>? IgnoreRuleIds);

/// <summary>
/// Fields already validated against the account. <c>AiFields</c> lists what the AI filled (the "IA" chip):
/// value, name, date, status, description, subCategory, lines, paymentMethod, invoice, repeatMonthly.
/// </summary>
public record MovementDraftOutput(
    string DocumentType,
    string Kind,
    string? Name,
    decimal? Value,
    string? Currency,
    DateTime? Date,
    string Status,
    string? Description,
    DraftSubCategoryOutput? SubCategory,
    DraftPaymentMethodOutput? PaymentMethod,
    DraftInvoiceOutput? Invoice,
    IReadOnlyList<DraftLineOutput>? Lines,
    bool RepeatMonthly,
    IReadOnlyList<string> AiFields)
{
    /// <summary>
    /// Payslip: each deduction becomes an expense with <see cref="WithholdingPaymentMethod"/> ("Retido na fonte");
    /// <c>Value</c> is the gross and the lines the income items, so the balance moves by the net.
    /// </summary>
    public IReadOnlyList<DraftWithholdingOutput>? Withholdings { get; init; }

    /// <summary>Payslip: the net printed on the document.</summary>
    public decimal? NetValue { get; init; }

    /// <summary>Payslip: the deductions a rule left out. The printed net does not have them: gross − withholdings − this = net.</summary>
    public decimal IgnoredDeductions { get; init; }

    /// <summary>Payslip: the account's "Retido na fonte" method, when it has an active one.</summary>
    public DraftPaymentMethodOutput? WithholdingPaymentMethod { get; init; }

    /// <summary>What was not paid with money; <c>Value</c> is what was paid.</summary>
    public DraftDiscountOutput? Discount { get; init; }

    /// <summary><c>value + discount.value</c>: the price on the receipt.</summary>
    public decimal? GrossValue { get; init; }

    /// <summary>The bank's schedule of a purchase in installments; <c>Value</c> is the purchase.</summary>
    public IReadOnlyList<DraftInstallmentOutput>? InstallmentPlan { get; init; }

    /// <summary>
    /// A receipt paid with 2 or 3 methods: each one with what it paid, adding up to <c>Value</c>, the first being
    /// <c>PaymentMethod</c>. The last one takes the rest when the purchase is saved.
    /// </summary>
    public IReadOnlyList<DraftPaymentOutput>? Payments { get; init; }
}

public record DraftPaymentOutput(DraftPaymentMethodOutput PaymentMethod, decimal Value);

public record DraftInstallmentOutput(DateTime Date, decimal Value);

public record DraftDiscountOutput(decimal Value, string Kind);

public record DraftWithholdingOutput(string Label, DraftSubCategoryOutput? SubCategory, decimal Value);

public record DraftSubCategoryOutput(string Id, string Name, string CategoryId, string CategoryName, string? Icon, string? Color);

/// <summary>With <c>Kind = 3</c> (credit) this is the card.</summary>
public record DraftPaymentMethodOutput(string Id, string Name, int Kind);

public record DraftInvoiceOutput(int Year, int Month);

/// <summary><c>SubCategory</c> is null only on a payslip line the AI could not classify.</summary>
public record DraftLineOutput(string? Label, DraftSubCategoryOutput? SubCategory, decimal Value);

/// <summary><c>Limit</c> null = unlimited.</summary>
public record AiUsageOutput(int Used, long? Limit);

/// <summary>
/// Body of <c>POST .../ai-draft/{draftId}/movements</c> (payslip): every movement to save, all or nothing; the file
/// becomes the attachment of the first one.
/// </summary>
public record AiDraftMovementsInput
{
    public List<Resquests.RegisterFinancialMovementInput> Movements { get; init; } = [];
}

/// <summary><c>GET .../ai-draft/status</c>: whether to show "Importar de PDF".</summary>
public record AiStatusOutput(bool Enabled, int Used, long? Limit);
