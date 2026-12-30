using System.Text.Json.Serialization;

namespace Andor.Accounts.Application.Ai;

/// <summary>Configuration section <c>Ai</c>; the key comes from the <c>anthropic-api-key</c> secret (ConfigVault).</summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public string? ApiKey { get; set; }

    /// <summary>The cheapest Claude model today; never hard-coded in the extractor.</summary>
    public string Model { get; set; } = "claude-haiku-5-5";

    /// <summary>Thinking is on by default on Haiku 5.5 and counts as output: a bill of several pages can need more than 4000.</summary>
    public int MaxTokens { get; set; } = 8000;

    /// <summary>A whole document written down once (Larito's chat): more output than a proposal.</summary>
    public int ReadingMaxTokens { get; set; } = 8000;

    /// <summary>low | medium | high. Simple extraction needs no more than low.</summary>
    public string Effort { get; set; } = "low";

    /// <summary>Enough for an answer of <see cref="MaxTokens"/>.</summary>
    public int TimeoutSeconds { get; set; } = 90;

    /// <summary>A statement has one row per transaction (~100 tokens each): far more output than a single bill.</summary>
    public int StatementMaxTokens { get; set; } = 20000;

    /// <summary>Reading a long statement takes minutes; keep it under the proxy timeout (YARP accounts_cluster).</summary>
    public int StatementTimeoutSeconds { get; set; } = 180;

    /// <summary>Price of each model in use, by its id, to charge credits (<see cref="AiCredits"/>).</summary>
    public Dictionary<string, AiModelPrice> Prices { get; set; } = [];
}

public sealed record DocumentFile(byte[] Content, string ContentType, string FileName);

/// <summary>What the AI may see of the account: ids and names only, never values of other movements.</summary>
public sealed record ExtractionContext(
    string Currency,
    DateOnly Today,
    IReadOnlyList<ContextSubCategory> SubCategories,
    IReadOnlyList<ContextPaymentMethod> PaymentMethods,
    IReadOnlyList<KnownMerchant> KnownMerchants);

/// <summary><paramref name="Type"/>: expense | income.</summary>
public sealed record ContextSubCategory(Guid Id, string Name, Guid CategoryId, string CategoryName, string Type, string? Icon, string? Color)
{
    public DateOnly? ValidFrom { get; init; }

    public DateOnly? ValidTo { get; init; }
}

/// <summary><paramref name="KindCode"/>: cash, debit, credit, pix, …; a card is a method with kind credit.</summary>
public sealed record ContextPaymentMethod(Guid Id, string Name, int Kind, string KindCode, int? ClosingDay, int? DueDay, string? Color,
    string? Last4 = null)
{
    public DateOnly? ValidFrom { get; init; }

    public DateOnly? ValidTo { get; init; }
}

/// <summary>Name as in the statement → the subcategory and method most used with it in this account.</summary>
public sealed record KnownMerchant(string Name, Guid? SubCategoryId, Guid? PaymentMethodId, int Count);

/// <summary>The strict schema the model fills (structured outputs). Anything outside it is dropped.</summary>
public sealed record ProposedMovement
{
    public string? DocumentType { get; init; }
    public string? Type { get; init; }
    public string? Name { get; init; }

    /// <summary>Tax number of the issuer as printed, empty when there is none: what recognizes a supplier in the rules.</summary>
    public string? IssuerTaxId { get; init; }
    public decimal? Amount { get; init; }
    public string? Currency { get; init; }
    public string? IssueDate { get; init; }
    public string? DueDate { get; init; }
    public string? PaidDate { get; init; }
    public string? Description { get; init; }
    public string? PaymentMethodId { get; init; }
    public string? SubCategoryId { get; init; }
    public List<ProposedLine>? Lines { get; init; }
    public bool? RepeatMonthly { get; init; }
    public ProposedConfidence? Confidence { get; init; }

    /// <summary>Payslip: the deductions (tax, social security, health insurance…), positive amounts.</summary>
    public List<ProposedWithholding>? Withholdings { get; init; }

    /// <summary>Payslip: the net pay printed on the document (gross − withholdings).</summary>
    public decimal? NetAmount { get; init; }

    /// <summary>Purchase partly settled with store balance: what was not paid with money.</summary>
    public ProposedDiscount? Discount { get; init; }

    /// <summary>The bank's schedule of a purchase in installments, in order; empty when the document has none.</summary>
    public List<ProposedInstallment>? InstallmentPlan { get; init; }

    /// <summary>A receipt paid with more than one method (meal card + credit card…): each method and what it paid; empty otherwise.</summary>
    public List<ProposedPayment>? Payments { get; init; }

    /// <summary>Items that are not what the store mainly sells (perfume in a supermarket); empty in most documents.</summary>
    public List<ProposedOddItem>? OddItems { get; init; }
}

/// <summary><c>Group</c>: one of <see cref="Domain.Ai.ItemGroups"/>.</summary>
public sealed record ProposedOddItem
{
    public string? Label { get; init; }
    public string? Group { get; init; }

    /// <summary>The category of the item itself; empty when none fits.</summary>
    public string? SubCategoryId { get; init; }
    public decimal Amount { get; init; }
}

public sealed record ProposedPayment
{
    public string? PaymentMethodId { get; init; }
    public decimal Amount { get; init; }
}

public sealed record ProposedInstallment
{
    public string? Date { get; init; }
    public decimal Amount { get; init; }
}

public sealed record ProposedDiscount
{
    public decimal Amount { get; init; }
    public string? Kind { get; init; }
}

public sealed record ProposedWithholding
{
    public string? Label { get; init; }
    public string? SubCategoryId { get; init; }
    public decimal Amount { get; init; }
}

public sealed record ProposedLine
{
    public string? Label { get; init; }

    /// <summary>The service of a part of a document read in the chat (see <c>DocumentPart</c>); the import does not fill it.</summary>
    [JsonIgnore]
    public string? Service { get; init; }
    public string? SubCategoryId { get; init; }
    public decimal Amount { get; init; }
}

public sealed record ProposedConfidence
{
    public double? Amount { get; init; }
    public double? Name { get; init; }
    public double? Date { get; init; }
    public double? Category { get; init; }
    public double? PaymentMethod { get; init; }
}

public enum ExtractionStatus
{
    Ok = 1,
    NotConfigured = 2,

    /// <summary>Timeout, overload, refusal or truncated output: "Não consegui ler agora".</summary>
    Unavailable = 3,
}

public sealed record ExtractionResult(ExtractionStatus Status, ProposedMovement? Proposal, long InputTokens, long OutputTokens, string Model)
{
    [JsonIgnore]
    public bool IsOk => Status == ExtractionStatus.Ok && Proposal is not null;

    public static ExtractionResult Failed(ExtractionStatus status, string model, long input = 0, long output = 0)
        => new(status, null, input, output, model);
}

/// <summary>
/// A bank or card statement (or any document with several transactions) as the model reads it: one row per
/// transaction, nothing else (balances, totals, payments of the previous bill and installment plans are left out).
/// </summary>
public sealed record ProposedStatement
{
    /// <summary>bank_statement | card_statement | other.</summary>
    public string? DocumentType { get; init; }

    public string? Currency { get; init; }

    /// <summary>Card statement: the card (a method of kind credit) every row was charged to.</summary>
    public string? PaymentMethodId { get; init; }

    public List<ProposedStatementRow>? Rows { get; init; }
}

public sealed record ProposedStatementRow
{
    public string? Date { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }

    /// <summary>Positive; the direction is in <see cref="Type"/>.</summary>
    public decimal Amount { get; init; }

    /// <summary>expense | income.</summary>
    public string? Type { get; init; }

    public string? SubCategoryId { get; init; }
    public string? PaymentMethodId { get; init; }
}

public sealed record StatementExtractionResult(
    ExtractionStatus Status,
    ProposedStatement? Statement,
    long InputTokens,
    long OutputTokens,
    string Model)
{
    [JsonIgnore]
    public bool IsOk => Status == ExtractionStatus.Ok && Statement is not null;

    public static StatementExtractionResult Failed(ExtractionStatus status, string model, long input = 0, long output = 0)
        => new(status, null, input, output, model);
}

/// <summary>Reads a statement into many rows ("Importar de PDF" in the list, reviewed like a spreadsheet).</summary>
public interface IStatementExtractor
{
    bool IsConfigured { get; }

    Task<StatementExtractionResult> ExtractStatementAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken);
}

/// <summary>Reads an invoice, receipt or payment proof. Behind an interface to switch provider (or a local model).</summary>
public interface IDocumentExtractor
{
    bool IsConfigured { get; }

    Task<ExtractionResult> ExtractAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken);
}
