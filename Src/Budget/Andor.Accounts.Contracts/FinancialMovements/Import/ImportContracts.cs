using Andor.Accounts.Contracts.FinancialMovements.Response;

namespace Andor.Accounts.Contracts.FinancialMovements.Import;

/// <summary>Answer of <c>POST .../import/preview</c>. Nothing is saved.</summary>
public record ImportPreviewOutput(
    string FileName,
    string DetectedLanguage,
    IReadOnlyList<ImportPreviewRowOutput> Rows,
    ImportPreviewSummaryOutput Summary)
{
    /// <summary>spreadsheet | statement (a PDF/image read by the AI).</summary>
    public string Source { get; init; } = ImportSources.Spreadsheet;

    /// <summary>Statement: bank_statement | card_statement | other, as the AI classified it.</summary>
    public string? DocumentType { get; init; }

    /// <summary>Statement: the AI quota after this reading.</summary>
    public AiUsageOutput? Usage { get; init; }
}

public static class ImportSources
{
    public const string Spreadsheet = "spreadsheet";
    public const string Statement = "statement";
}

/// <summary>
/// One data row. <c>Line</c> is the Excel row (header = 1). <c>Date</c> as <c>yyyy-MM-dd</c> (null when invalid, with
/// <c>RawDate</c> for the person to fix). <c>Type</c>: expense | income. <c>Status</c>: realized | planned.
/// </summary>
public record ImportPreviewRowOutput(
    int Line,
    string? Date,
    string? RawDate,
    string Name,
    string? Description,
    decimal? Value,
    string Type,
    ImportSubCategoryOutput? SubCategory,
    bool SubCategoryAuto,
    ImportPaymentMethodOutput? PaymentMethod,
    bool PaymentMethodAuto,
    string Status,
    MovementInvoiceOutput? Invoice,
    IReadOnlyList<ImportRowErrorOutput> Errors,
    ImportDuplicateOutput? DuplicateOf);

public record ImportSubCategoryOutput(string Id, string Name, string CategoryId, string CategoryName);

/// <summary><c>Kind</c>: cash, debit, credit, pix, transfer, automatic_debit, boleto, withheld_at_source, mbway, multibanco.</summary>
public record ImportPaymentMethodOutput(string Id, string Name, string Kind);

/// <summary>
/// <c>Code</c>: invalid_date, date_required, name_required, name_too_long, invalid_value, type_required, invalid_type,
/// category_not_found, subcategory_not_found, subcategory_wrong_category, subcategory_wrong_type, no_category,
/// payment_not_found, payment_inactive, invoice_payment_not_allowed, no_payment, invalid_status, description_too_long.
/// </summary>
public record ImportRowErrorOutput(string Field, string Code, string Message);

/// <summary>An existing movement (<c>Id</c>, <c>Date</c>, <c>Name</c>, <c>Value</c>) or an earlier row of the file (<c>Line</c>).</summary>
public record ImportDuplicateOutput(string? Id, string? Date, string? Name, decimal? Value, int? Line);

/// <summary><c>Net</c> = income − expenses of the ready rows.</summary>
public record ImportPreviewSummaryOutput(int Total, int AutoSuggested, int WithErrors, int Duplicates, int Ready, decimal Net);

/// <summary>Body of <c>POST .../import</c>: only the rows to import.</summary>
public record ImportMovementsInput
{
    public string FileName { get; init; } = string.Empty;

    /// <summary>spreadsheet (default) | statement: the movements get the origin of the AI import.</summary>
    public string? Source { get; init; }

    /// <summary>Rows of the file the person chose not to import ("N ignoradas" in the account history).</summary>
    public int Skipped { get; init; }

    public List<ImportMovementRowInput> Rows { get; init; } = [];
}

public record ImportMovementRowInput
{
    public int Line { get; init; }
    public DateTime Date { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public decimal Value { get; init; }

    /// <summary>expense | income.</summary>
    public string Type { get; init; } = "expense";
    public Guid SubCategoryId { get; init; }
    public Guid PaymentMethodId { get; init; }

    /// <summary>realized | planned; ignored on credit (from the date).</summary>
    public string? Status { get; init; }
}

/// <summary>On success the totals; on a 400, <c>Errors</c> lists every invalid row and nothing was saved.</summary>
public record ImportResultOutput(
    int Imported,
    string? BatchId,
    int CreditPurchases,
    IReadOnlyList<ImportInvoiceOutput> Invoices,
    IReadOnlyList<ImportLineErrorOutput> Errors)
{
    /// <summary>The created movements, in the order of the rows.</summary>
    public IReadOnlyList<string> MovementIds { get; init; } = [];
}

public record ImportInvoiceOutput(string CardId, string Card, int Year, int Month, int Count);

public record ImportLineErrorOutput(int Line, string Field, string Message);
