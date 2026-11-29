namespace Andor.Accounts.Contracts.FinancialMovements.Response;

/// <summary>Answer of <c>POST .../financial-movement/ai-draft</c>. The draft is never saved as a movement.</summary>
public record AiDraftOutput(
    string DraftId,
    string FileName,
    long SizeBytes,
    MovementDraftOutput Draft,
    IReadOnlyList<string> Warnings,
    AiUsageOutput Usage,
    bool FromCache);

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
    IReadOnlyList<string> AiFields);

public record DraftSubCategoryOutput(string Id, string Name, string CategoryId, string CategoryName, string? Icon, string? Color);

/// <summary>With <c>Kind = 3</c> (credit) this is the card.</summary>
public record DraftPaymentMethodOutput(string Id, string Name, int Kind);

public record DraftInvoiceOutput(int Year, int Month);

public record DraftLineOutput(string? Label, DraftSubCategoryOutput SubCategory, decimal Value);

/// <summary><c>Limit</c> null = unlimited.</summary>
public record AiUsageOutput(int Used, long? Limit);

/// <summary><c>GET .../ai-draft/status</c>: whether to show "Importar de PDF".</summary>
public record AiStatusOutput(bool Enabled, int Used, long? Limit);
