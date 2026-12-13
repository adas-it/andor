using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Andor.Accounts.Application.Import;

/// <summary>
/// Name comparison shared by the import (suggestion and duplicates), <c>name-suggestions</c> and the AI context. Only
/// for comparing: the stored <c>Name</c> is never changed.
/// </summary>
public static partial class MovementNames
{
    /// <summary>Upper case, no accents, no <c>*</c>, no digit runs of 4+, spaces collapsed ("MERCADONA *1234" → "MERCADONA").</summary>
    public static string Normalize(string? name)
    {
        var folded = Fold(name).Replace("*", " ", StringComparison.Ordinal);
        folded = LongDigits().Replace(folded, " ");
        return Spaces().Replace(folded, " ").Trim();
    }

    /// <summary>Upper case without accents and with single spaces (category, method and header names).</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var decomposed = text.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                _ = builder.Append(char.ToUpperInvariant(c));
            }
        }

        return Spaces().Replace(builder.ToString().Normalize(NormalizationForm.FormC), " ");
    }

    [GeneratedRegex(@"\d{4,}")]
    private static partial Regex LongDigits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>A cell as read: the text, plus the typed value when the cell is a date or a number.</summary>
public sealed record SpreadsheetCell(string Text, DateTime? Date = null, double? Number = null)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && Date is null && Number is null;
}

/// <summary>A data row by column key (<c>date</c>, <c>name</c>, …); <see cref="Line"/> is the Excel row number.</summary>
public sealed record SpreadsheetRow(int Line, IReadOnlyDictionary<string, SpreadsheetCell> Cells)
{
    public SpreadsheetCell Cell(string key) => Cells.TryGetValue(key, out var cell) ? cell : new SpreadsheetCell(string.Empty);
}

public enum SpreadsheetError
{
    None = 0,
    InvalidType = 1,
    TooLarge = 2,
    TooManyRows = 3,
    MissingColumns = 4,
    Corrupted = 5,
}

/// <summary>Values of the three languages, folded (<see cref="MovementNames.Fold"/>) → code.</summary>
public sealed record ImportVocabulary(
    IReadOnlyDictionary<string, string> Types,
    IReadOnlyDictionary<string, string> Statuses,
    IReadOnlyList<string> CreditLabelPrefixes,
    IReadOnlySet<string> ExampleRows,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Labels = null)
{
    /// <summary>A stored name typed as itself or as its translation in any language (template names are i18n keys).</summary>
    public bool Matches(string storedName, string folded)
        => MovementNames.Fold(storedName) == folded ||
           (Labels is not null && Labels.TryGetValue(storedName, out var labels) && labels.Any(l => MovementNames.Fold(l) == folded));

    /// <summary>The key used to recognise the template examples (folded cells joined by <c>|</c>).</summary>
    public static string RowKey(IEnumerable<string> cells) => string.Join('|', cells.Select(MovementNames.Fold));
}

public sealed record SpreadsheetContent(
    SpreadsheetError Error,
    string DetectedLanguage,
    IReadOnlyList<SpreadsheetRow> Rows,
    IReadOnlyList<string> MissingColumns,
    ImportVocabulary Vocabulary)
{
    public static SpreadsheetContent Failed(SpreadsheetError error, ImportVocabulary vocabulary, IReadOnlyList<string>? missing = null)
        => new(error, "pt-BR", [], missing ?? [], vocabulary);
}

public interface ISpreadsheetReader
{
    public const long MaxSizeBytes = 5 * 1024 * 1024;
    public const int MaxRows = 500;

    /// <summary>Reads the data sheet (xlsx or csv) in any of the 3 languages. Never throws for a bad file.</summary>
    SpreadsheetContent Read(byte[] content, string fileName);
}

public sealed record ImportTemplateFile(byte[] Content, string ContentType, string FileName);

public interface IImportTemplateWriter
{
    /// <summary><paramref name="format"/>: xlsx | csv; <paramref name="lang"/>: pt-BR | en | es.</summary>
    ImportTemplateFile Write(ImportContext context, string lang, string format, DateTime utcNow);
}

public sealed record ImportCategory(Guid Id, string Name, string Type, int Order);

public sealed record ImportSubCategory(Guid Id, string Name, Guid CategoryId, string CategoryName, string Type, int Order)
{
    public DateOnly? ValidFrom { get; init; }

    public DateOnly? ValidTo { get; init; }
}

public sealed record ImportPaymentMethod(Guid Id, string Name, int Kind, string KindCode, bool IsActive, int? ClosingDay)
{
    public DateOnly? ValidFrom { get; init; }

    public DateOnly? ValidTo { get; init; }
}

public sealed record ExistingMovement(Guid Id, DateOnly Date, string NormalizedName, string Name, decimal Value);

/// <summary>Everything about the account the template, the preview and the import need.</summary>
public sealed record ImportContext(
    string AccountName,
    string Currency,
    IReadOnlyList<ImportCategory> Categories,
    IReadOnlyList<ImportSubCategory> SubCategories,
    IReadOnlyList<ImportPaymentMethod> PaymentMethods,
    IReadOnlyDictionary<string, NameHistory> History,
    IReadOnlyDictionary<Guid, int> SubCategoryUsage)
{
    /// <summary>Usable in the import: active, not the "Pagamento de fatura" system method.</summary>
    public IEnumerable<ImportPaymentMethod> UsableMethods
        => PaymentMethods.Where(m => m.IsActive && m.Kind != (int)Domain.PaymentMethods.PaymentMethodKind.InvoicePayment);
}

/// <summary>Most used subcategory and method of a normalized name in the account.</summary>
public sealed record NameHistory(Guid? SubCategoryId, Guid? PaymentMethodId, int Count);

public interface IMovementHistoryLookup
{
    /// <summary>Normalized name → most used subcategory/method since <paramref name="since"/>, plus usage per subcategory.</summary>
    Task<(IReadOnlyDictionary<string, NameHistory> Names, IReadOnlyDictionary<Guid, int> SubCategoryUsage)> NamesAsync(Guid accountId,
        DateTime since, CancellationToken cancellationToken);

    /// <summary>Movements (not deleted) between the dates, for the duplicate check.</summary>
    Task<IReadOnlyList<ExistingMovement>> BetweenAsync(Guid accountId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>A stored import of this key (idempotency), as its JSON answer.</summary>
    Task<string?> ImportResultAsync(Guid accountId, string idempotencyKey, CancellationToken cancellationToken);
}
