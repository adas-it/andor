using System.Globalization;
using System.Text;
using Andor.Accounts.Application.Import;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.Imports;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Infrastructure.Context;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Import;

/// <summary>The vocabulary of the three languages (headers, types, statuses, card label, examples, template labels).</summary>
public static class ImportLanguages
{
    public static IReadOnlyDictionary<string, ImportTexts> Texts => ImportTexts.Embedded;

    public static ImportVocabulary Vocabulary { get; } = BuildVocabulary();

    private static ImportVocabulary BuildVocabulary()
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal) { ["EXPENSE"] = "expense", ["INCOME"] = "income" };
        // recognized only to be refused with its own message: a card cash advance is added from the movement dialog
        foreach (var transfer in new[] { "Transfer", "Transferência", "Transferencia" })
        {
            types[MovementNames.Fold(transfer)] = "transfer";
        }

        var statuses = new Dictionary<string, string>(StringComparer.Ordinal) { ["REALIZED"] = "realized", ["PLANNED"] = "planned" };
        var prefixes = new List<string>();
        var examples = new HashSet<string>(StringComparer.Ordinal);
        foreach (var texts in Texts.Values)
        {
            foreach (var (code, label) in texts.Types)
            {
                types[MovementNames.Fold(label)] = code;
            }

            foreach (var (code, label) in texts.Statuses)
            {
                statuses[MovementNames.Fold(label)] = code;
            }

            var prefix = MovementNames.Fold(string.Format(CultureInfo.InvariantCulture, texts.CreditLabel, string.Empty));
            if (prefix.Length > 0 && !prefixes.Contains(prefix))
            {
                prefixes.Add(prefix);
            }

            foreach (var example in texts.Examples)
            {
                examples.Add(ImportVocabulary.RowKey(example));
            }
        }

        var labels = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var key in ImportTexts.EmbeddedLabels.Values.SelectMany(l => l.Keys).Distinct())
        {
            labels[key] = ImportTexts.EmbeddedLabels.Values.Select(l => l.GetValueOrDefault(key)).OfType<string>().ToList();
        }

        return new ImportVocabulary(types, statuses, prefixes, examples, labels);
    }

    /// <summary>Folded header → column key, for every language (plus the keys themselves).</summary>
    public static IReadOnlyDictionary<string, (string Key, string Lang)> Headers { get; } = BuildHeaders();

    private static Dictionary<string, (string Key, string Lang)> BuildHeaders()
    {
        var headers = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var key in ImportTexts.ColumnOrder)
        {
            headers[MovementNames.Fold(key)] = (key, string.Empty);
        }

        foreach (var (lang, texts) in Texts)
        {
            foreach (var (key, label) in texts.Columns)
            {
                headers.TryAdd(MovementNames.Fold(label), (key, lang));
            }
        }

        return headers;
    }

    public static string Slug(string text)
    {
        var folded = MovementNames.Fold(text).ToLowerInvariant();
        var builder = new StringBuilder();
        foreach (var c in folded)
        {
            _ = builder.Append(char.IsLetterOrDigit(c) ? c : '-');
        }

        var slug = string.Join('-', builder.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length == 0 ? "conta" : slug[..Math.Min(slug.Length, 40)];
    }
}

/// <summary>
/// Reads the data sheet: "Movimentos/Transactions/Movimientos" (or the first visible sheet), header within the first 5
/// rows, columns in any order and any of the 3 languages, formulas by their cached value. CSV with any separator.
/// </summary>
public sealed class SpreadsheetReader : ISpreadsheetReader
{
    private const int HeaderSearchRows = 5;

    public SpreadsheetContent Read(byte[] content, string fileName)
    {
        var vocabulary = ImportLanguages.Vocabulary;
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is not (".xlsx" or ".csv") || content.Length == 0)
        {
            return SpreadsheetContent.Failed(SpreadsheetError.InvalidType, vocabulary);
        }

        if (content.Length > ISpreadsheetReader.MaxSizeBytes)
        {
            return SpreadsheetContent.Failed(SpreadsheetError.TooLarge, vocabulary);
        }

        try
        {
            var table = extension == ".csv" ? ReadCsv(content) : ReadXlsx(content);
            return table is null ? SpreadsheetContent.Failed(SpreadsheetError.InvalidType, vocabulary) : FromTable(table, vocabulary);
        }
        catch (Exception)
        {
            return SpreadsheetContent.Failed(SpreadsheetError.Corrupted, vocabulary);
        }
    }

    /// <summary>Row number (1-based) → cells. Null for a workbook with macros.</summary>
    private static List<(int Line, List<SpreadsheetCell> Cells)>? ReadXlsx(byte[] content)
    {
        if (Encoding.ASCII.GetString(content).Contains("vbaProject.bin", StringComparison.Ordinal))
        {
            return null; // .xlsm renamed: macros are refused
        }

        using var stream = new MemoryStream(content, false);
        using var workbook = new XLWorkbook(stream);
        var names = ImportLanguages.Texts.Values.Select(t => MovementNames.Fold(t.Sheets.Data)).ToHashSet();
        var sheet = workbook.Worksheets.FirstOrDefault(w => names.Contains(MovementNames.Fold(w.Name)))
                    ?? workbook.Worksheets.FirstOrDefault(w => w.Visibility == XLWorksheetVisibility.Visible)
                    ?? workbook.Worksheets.First();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
        var lastColumn = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
        var rows = new List<(int, List<SpreadsheetCell>)>();
        for (var r = 1; r <= Math.Min(lastRow, ISpreadsheetReader.MaxRows + HeaderSearchRows + 600); r++)
        {
            var cells = new List<SpreadsheetCell>(lastColumn);
            for (var c = 1; c <= lastColumn; c++)
            {
                cells.Add(Cell(sheet.Cell(r, c)));
            }

            rows.Add((r, cells));
        }

        if (lastRow > ISpreadsheetReader.MaxRows + HeaderSearchRows + 600)
        {
            rows.Add((lastRow, [new SpreadsheetCell("…")])); // enough to report "too many rows"
        }

        return rows;
    }

    private static SpreadsheetCell Cell(IXLCell cell)
    {
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;
        if (value.IsBlank)
        {
            return new SpreadsheetCell(string.Empty);
        }

        if (value.IsDateTime)
        {
            return new SpreadsheetCell(cell.GetFormattedString(), value.GetDateTime());
        }

        if (value.IsNumber)
        {
            return new SpreadsheetCell(value.GetNumber().ToString(CultureInfo.InvariantCulture), null, value.GetNumber());
        }

        return new SpreadsheetCell(value.ToString(CultureInfo.InvariantCulture));
    }

    private static List<(int Line, List<SpreadsheetCell> Cells)> ReadCsv(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content, false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectDelimiter = true,
            DetectDelimiterValues = [";", ",", "\t"],
            HasHeaderRecord = false,
            BadDataFound = null,
            MissingFieldFound = null,
        };
        using var csv = new CsvReader(reader, config);
        var rows = new List<(int, List<SpreadsheetCell>)>();
        var line = 0;
        while (csv.Read())
        {
            line++;
            rows.Add((line, (csv.Parser.Record ?? []).Select(v => new SpreadsheetCell(v ?? string.Empty)).ToList()));
            if (line > ISpreadsheetReader.MaxRows + HeaderSearchRows + 600)
            {
                break;
            }
        }

        return rows;
    }

    private sealed record Header(int Index, Dictionary<int, string> Columns, Dictionary<string, int> LanguageVotes);

    /// <summary>The first of the first rows that names at least 3 known columns.</summary>
    private static Header? FindHeader(List<(int Line, List<SpreadsheetCell> Cells)> table)
        => Enumerable.Range(0, Math.Min(HeaderSearchRows, table.Count))
            .Select(i => ReadHeader(i, table[i].Cells))
            .FirstOrDefault(h => h.Columns.Count >= 3);

    private static Header ReadHeader(int index, List<SpreadsheetCell> cells)
    {
        var columns = new Dictionary<int, string>();
        var votes = new Dictionary<string, int>();
        for (var c = 0; c < cells.Count; c++)
        {
            if (!ImportLanguages.Headers.TryGetValue(MovementNames.Fold(cells[c].Text), out var header) || columns.ContainsValue(header.Key))
            {
                continue;
            }

            columns[c] = header.Key;
            if (header.Lang.Length > 0)
            {
                votes[header.Lang] = votes.GetValueOrDefault(header.Lang) + 1;
            }
        }

        return new Header(index, columns, votes);
    }

    private static SpreadsheetRow ToRow(int line, List<SpreadsheetCell> cells, Dictionary<int, string> columns)
    {
        var byKey = new Dictionary<string, SpreadsheetCell>(StringComparer.Ordinal);
        foreach (var (index, key) in columns)
        {
            byKey[key] = index < cells.Count ? cells[index] : new SpreadsheetCell(string.Empty);
        }

        return new SpreadsheetRow(line, byKey);
    }

    private static SpreadsheetContent FromTable(List<(int Line, List<SpreadsheetCell> Cells)> table, ImportVocabulary vocabulary)
    {
        if (FindHeader(table) is not { } header)
        {
            return SpreadsheetContent.Failed(SpreadsheetError.MissingColumns, vocabulary, ImportTexts.RequiredColumns);
        }

        var (headerIndex, columns, votes) = header;
        var missing = ImportTexts.RequiredColumns.Where(k => !columns.ContainsValue(k)).ToList();
        if (missing.Count > 0)
        {
            return SpreadsheetContent.Failed(SpreadsheetError.MissingColumns, vocabulary, missing);
        }

        var rows = table.Skip(headerIndex + 1)
            .Where(x => !x.Cells.All(c => c.IsEmpty))
            .Select(x => ToRow(x.Line, x.Cells, columns))
            .ToList();

        if (rows.Count > ISpreadsheetReader.MaxRows)
        {
            return SpreadsheetContent.Failed(SpreadsheetError.TooManyRows, vocabulary);
        }

        var language = votes.Count == 0 ? "pt-BR" : votes.OrderByDescending(v => v.Value).ThenBy(v => v.Key == "pt-BR" ? 0 : 1).First().Key;
        return new SpreadsheetContent(SpreadsheetError.None, language, rows, [], vocabulary);
    }
}

/// <summary>
/// The template of an account: the base template of the language + the hidden "Lists" sheet (categories,
/// subcategories per category, active methods without "Pagamento de fatura", types, statuses), defined names, the
/// list validations (subcategory dependent on the category) and the account line.
/// </summary>
public sealed class ImportTemplateWriter : IImportTemplateWriter
{
    private static byte[] BaseTemplate(string lang)
    {
        var assembly = typeof(ImportTemplateWriter).Assembly;
        var resource = assembly.GetManifestResourceNames().First(n => n.EndsWith($"movimentos.{lang}.xlsx", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public ImportTemplateFile Write(ImportContext context, string lang, string format, DateTime utcNow)
    {
        lang = ImportTexts.NormalizeLanguage(lang);
        var texts = ImportLanguages.Texts[lang];
        var slug = ImportLanguages.Slug(context.AccountName);
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            var header = string.Join(texts.CsvSeparator, ImportTexts.ColumnOrder.Select(texts.Column));
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(header + "\r\n")).ToArray();
            return new ImportTemplateFile(bytes, "text/csv", $"lemven-modelo-{slug}-{lang}.csv");
        }

        using var input = new MemoryStream(BaseTemplate(lang), false);
        using var workbook = new XLWorkbook(input);
        var data = workbook.Worksheet(texts.Sheets.Data);
        var lists = workbook.Worksheet(texts.Sheets.Lists);
        var instructions = workbook.Worksheet(texts.Sheets.Instructions);
        var sheet = $"'{texts.Sheets.Lists.Replace("'", "''", StringComparison.Ordinal)}'";

        string Label(string name) => ImportTexts.Label(name, lang);

        // types and statuses
        lists.Cell(1, 4).Value = texts.Types["expense"];
        lists.Cell(2, 4).Value = texts.Types["income"];
        lists.Cell(1, 5).Value = texts.Statuses["realized"];
        lists.Cell(2, 5).Value = texts.Statuses["planned"];
        _ = workbook.DefinedNames.Add("TYPES", lists.Range(1, 4, 2, 4));
        _ = workbook.DefinedNames.Add("STATUSES", lists.Range(1, 5, 2, 5));

        // categories (expense first) with the defined name of their subcategory column
        var categories = context.Categories
            .Where(c => context.SubCategories.Any(s => s.CategoryId == c.Id))
            .OrderBy(c => c.Type == "expense" ? 0 : 1).ThenBy(c => c.Order).ThenBy(c => Label(c.Name), StringComparer.CurrentCulture)
            .ToList();
        for (var i = 0; i < categories.Count; i++)
        {
            var category = categories[i];
            var subNames = context.SubCategories.Where(s => s.CategoryId == category.Id).OrderBy(s => s.Order)
                .Select(s => Label(s.Name)).Distinct().ToList();
            var column = 6 + i;
            for (var r = 0; r < subNames.Count; r++)
            {
                lists.Cell(r + 1, column).Value = subNames[r];
            }

            var definedName = $"SUB_{i + 1}";
            _ = workbook.DefinedNames.Add(definedName, lists.Range(1, column, Math.Max(1, subNames.Count), column));
            lists.Cell(i + 1, 1).Value = Label(category.Name);
            lists.Cell(i + 1, 2).Value = definedName;
        }

        // payment methods: active, no invoice payment, cards as "Crédito {nome}"
        var methods = context.UsableMethods
            .Select(m => m.Kind == (int)PaymentMethodKind.Credit ? texts.CardLabel(Label(m.Name)) : Label(m.Name))
            .Distinct()
            .ToList();
        for (var i = 0; i < methods.Count; i++)
        {
            lists.Cell(i + 1, 3).Value = methods[i];
        }

        var first = BaseTemplateBuilder.FirstDataRow;
        var last = BaseTemplateBuilder.LastDataRow;
        IXLDataValidation ListValidation(string columnKey, string formula)
        {
            var column = BaseTemplateBuilder.ColumnNumber(columnKey);
            var validation = data.Range(first, column, last, column).CreateDataValidation();
            validation.List(formula, true);
            BaseTemplateBuilder.Messages(validation, texts, "list");
            return validation;
        }

        _ = ListValidation(ImportTexts.ColumnType, "=TYPES");
        _ = ListValidation(ImportTexts.ColumnStatus, "=STATUSES");
        if (categories.Count > 0)
        {
            _ = workbook.DefinedNames.Add("CATEGORIES", lists.Range(1, 1, categories.Count, 1));
            _ = ListValidation(ImportTexts.ColumnCategory, "=CATEGORIES");
            var categoryCell = data.Cell(first, BaseTemplateBuilder.ColumnNumber(ImportTexts.ColumnCategory)).Address.ToStringRelative(false);
            var categoryColumn = new string(categoryCell.TakeWhile(char.IsLetter).ToArray());
            _ = ListValidation(ImportTexts.ColumnSubCategory,
                $"=INDIRECT(INDEX({sheet}!$B$1:$B${categories.Count},MATCH(${categoryColumn}{first},{sheet}!$A$1:$A${categories.Count},0)))");
        }

        if (methods.Count > 0)
        {
            _ = workbook.DefinedNames.Add("PAYMENTS", lists.Range(1, 3, methods.Count, 3));
            _ = ListValidation(ImportTexts.ColumnPayment, "=PAYMENTS");
        }

        lists.Visibility = XLWorksheetVisibility.VeryHidden;
        _ = lists.Protect();

        var accountLine = string.Format(CultureInfo.InvariantCulture, texts.Instructions.AccountLine, context.AccountName, context.Currency,
            utcNow.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
        var marker = instructions.CellsUsed().FirstOrDefault(c => c.GetString() == BaseTemplateBuilder.AccountLineMarker);
        if (marker is not null)
        {
            marker.Value = accountLine;
        }

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return new ImportTemplateFile(output.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"lemven-modelo-{slug}-{lang}.xlsx");
    }
}

public class ImportBatchConfig : IEntityTypeConfiguration<ImportBatch>
{
    public void Configure(EntityTypeBuilder<ImportBatch> entity)
    {
        _ = entity.ToTable(nameof(ImportBatch), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
        _ = entity.Property(x => x.FileName).HasMaxLength(200).IsRequired();
        _ = entity.Property(x => x.ResultJson).IsRequired();
        _ = entity.HasIndex(x => new { x.AccountId, x.IdempotencyKey }).IsUnique();
    }
}

public sealed class MovementHistoryLookup(AccountsContext context) : IMovementHistoryLookup
{
    public async Task<(IReadOnlyDictionary<string, NameHistory> Names, IReadOnlyDictionary<Guid, int> SubCategoryUsage)> NamesAsync(
        Guid accountId, DateTime since, CancellationToken cancellationToken)
    {
        var id = Domain.Accounts.ValueObjects.AccountId.Load(accountId);
        var rows = await context.Set<FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == id && x.Date >= since)
            .OrderByDescending(x => x.Date)
            .Take(5000)
            .Select(x => new { x.Name, x.SubCategoryId, x.PaymentMethodId, Lines = x.Lines.Select(l => l.SubCategoryId).ToList() })
            .ToListAsync(cancellationToken);

        var names = rows
            .GroupBy(x => MovementNames.Normalize(x.Name))
            .Where(g => g.Key.Length > 0)
            .ToDictionary(
                g => g.Key,
                g => new NameHistory(
                    g.Where(x => x.SubCategoryId is not null).GroupBy(x => x.SubCategoryId!.Value.Value)
                        .OrderByDescending(s => s.Count()).Select(s => (Guid?)s.Key).FirstOrDefault(),
                    g.GroupBy(x => x.PaymentMethodId.Value).OrderByDescending(p => p.Count()).Select(p => (Guid?)p.Key).FirstOrDefault(),
                    g.Count()));
        var usage = rows
            .SelectMany(x => x.SubCategoryId is { } sub ? [sub.Value] : x.Lines.Select(l => l.Value))
            .GroupBy(x => x)
            .ToDictionary(g => g.Key, g => g.Count());
        return (names, usage);
    }

    public async Task<IReadOnlyList<ExistingMovement>> BetweenAsync(Guid accountId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var id = Domain.Accounts.ValueObjects.AccountId.Load(accountId);
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = to.ToDateTime(TimeOnly.MaxValue);
        var rows = await context.Set<FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == id && !x.IsDeleted && x.Date >= start && x.Date <= end)
            .Select(x => new { x.Id, x.Date, x.Name, x.Value })
            .ToListAsync(cancellationToken);
        return rows.Select(x => new ExistingMovement(x.Id.Value, DateOnly.FromDateTime(x.Date), MovementNames.Normalize(x.Name), x.Name, x.Value))
            .ToList();
    }

    public Task<string?> ImportResultAsync(Guid accountId, string idempotencyKey, CancellationToken cancellationToken)
        => context.Set<ImportBatch>().AsNoTracking()
            .Where(x => x.AccountId == accountId && x.IdempotencyKey == idempotencyKey)
            .Select(x => (string?)x.ResultJson)
            .FirstOrDefaultAsync(cancellationToken);
}
