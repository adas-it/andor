using System.Globalization;
using System.Text;
using Andor.Assets.Application.Import;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;

namespace Andor.Assets.Infrastructure;

/// <summary>Rows of a .csv (any separator) or .xlsx file. A workbook with macros is refused.</summary>
public sealed class BrokerTableReader : IBrokerTableReader
{
    private const int MaxLines = BrokerImportLimits.MaxRows + 200;
    private const int MaxColumns = 80;

    private static readonly HashSet<string> DataSheets =
        BrokerTemplateTexts.All.Select(t => ImportValues.Fold(t.DataSheet)).ToHashSet(StringComparer.Ordinal);

    public IReadOnlyList<TableRow>? Read(BrokerFile file)
    {
        try
        {
            return Path.GetExtension(file.Name).ToLowerInvariant() switch
            {
                ".csv" => ReadCsv(file.Content),
                ".xlsx" => ReadXlsx(file.Content),
                _ => null,
            };
        }
        catch (Exception)
        {
            return null; // a damaged file is an answer to the person, not a failure
        }
    }

    private static List<TableRow> ReadCsv(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content, false), EncodingOf(content), detectEncodingFromByteOrderMarks: true);
        using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectDelimiter = true,
            DetectDelimiterValues = [";", ",", "\t", "|"],
            HasHeaderRecord = false,
            BadDataFound = null,
            MissingFieldFound = null,
        });
        var rows = new List<TableRow>();
        while (rows.Count < MaxLines && csv.Read())
        {
            rows.Add(new TableRow(rows.Count + 1, (csv.Parser.Record ?? []).Take(MaxColumns).Select(v => new TableCell(v ?? string.Empty)).ToList()));
        }

        return rows;
    }

    /// <summary>Older bank and broker exports are not in UTF-8.</summary>
    private static Encoding EncodingOf(byte[] content)
    {
        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(content);
            return Encoding.UTF8;
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1;
        }
    }

    private static List<TableRow>? ReadXlsx(byte[] content)
    {
        if (Encoding.ASCII.GetString(content).Contains("vbaProject.bin", StringComparison.Ordinal))
        {
            return null;
        }

        using var stream = new MemoryStream(content, false);
        using var workbook = new XLWorkbook(stream);
        var visible = workbook.Worksheets.Where(w => w.Visibility == XLWorksheetVisibility.Visible).ToList();
        var sheet = visible.FirstOrDefault(w => DataSheets.Contains(ImportValues.Fold(w.Name)))
                    ?? visible.FirstOrDefault(w => (w.LastRowUsed()?.RowNumber() ?? 0) > 1)
                    ?? workbook.Worksheets.First();
        var lastRow = Math.Min(sheet.LastRowUsed()?.RowNumber() ?? 0, MaxLines);
        var lastColumn = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, MaxColumns);
        var rows = new List<TableRow>(lastRow);
        for (var r = 1; r <= lastRow; r++)
        {
            var cells = new List<TableCell>(lastColumn);
            for (var c = 1; c <= lastColumn; c++)
            {
                cells.Add(Cell(sheet.Cell(r, c)));
            }

            rows.Add(new TableRow(r, cells));
        }

        return rows;
    }

    private static TableCell Cell(IXLCell cell)
    {
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;
        if (value.IsBlank)
        {
            return TableCell.Empty;
        }

        if (value.IsDateTime)
        {
            return new TableCell(value.GetDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), value.GetDateTime());
        }

        if (value.IsNumber)
        {
            // 15 digits are what a workbook keeps: the rest is noise of the binary number
            var text = value.GetNumber().ToString("G15", CultureInfo.InvariantCulture);
            return new TableCell(text, null, decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));
        }

        return new TableCell(value.ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary>The downloadable Lemven template: a sheet to fill in, with the list of types, and one that explains it.</summary>
public sealed class BrokerTemplateWriter : IBrokerTemplateWriter
{
    private const int LastDataRow = 2000;

    public BrokerTemplateFile Write(BrokerTemplateTexts texts, string currency, string format)
    {
        var columns = BrokerTemplateTexts.ColumnOrder;
        if (format == "csv")
        {
            var header = string.Join(texts.CsvSeparator, columns.Select(c => texts.Columns[c]));
            return new BrokerTemplateFile([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(header + "\r\n")], "text/csv", $"{texts.FileName}.csv");
        }

        using var workbook = new XLWorkbook();
        var data = workbook.AddWorksheet(texts.DataSheet);
        var help = workbook.AddWorksheet(texts.HelpSheet);
        var kinds = BrokerRowKinds.All;

        for (var i = 0; i < columns.Count; i++)
        {
            var cell = data.Cell(1, i + 1);
            cell.Value = texts.Columns[columns[i]];
            Header(cell);
            var required = BrokerTemplateTexts.RequiredColumns.Contains(columns[i]);
            data.Column(i + 1).Width = columns[i] == BrokerTemplateTexts.ColName ? 32 : 20;
            cell.Style.Font.Italic = !required;
        }

        int Column(string key) => columns.ToList().IndexOf(key) + 1;
        data.Range(2, Column(BrokerTemplateTexts.ColDate), LastDataRow, Column(BrokerTemplateTexts.ColDate)).Style.DateFormat.Format = "dd/mm/yyyy";
        data.Range(2, Column(BrokerTemplateTexts.ColQuantity), LastDataRow, Column(BrokerTemplateTexts.ColQuantity)).Style.NumberFormat.Format = "0.##########";
        foreach (var amount in new[] { BrokerTemplateTexts.ColTotal, BrokerTemplateTexts.ColFees, BrokerTemplateTexts.ColResult,
                     BrokerTemplateTexts.ColGross, BrokerTemplateTexts.ColTax })
        {
            data.Range(2, Column(amount), LastDataRow, Column(amount)).Style.NumberFormat.Format = "#,##0.00";
        }

        data.SheetView.FreezeRows(1);

        // instructions: columns, types and invented examples
        help.Column(1).Width = 26;
        help.Column(2).Width = 100;
        var row = 1;
        help.Cell(row, 1).Value = texts.HelpTitle;
        help.Cell(row, 1).Style.Font.Bold = true;
        help.Cell(row++, 1).Style.Font.FontSize = 14;
        help.Cell(row++, 1).Value = string.Format(CultureInfo.InvariantCulture, texts.CurrencyLine, currency);
        row++;
        foreach (var key in columns)
        {
            help.Cell(row, 1).Value = texts.Columns[key];
            help.Cell(row, 1).Style.Font.Bold = true;
            help.Cell(row++, 2).Value = texts.ColumnHelp[key];
        }

        row++;
        help.Cell(row, 1).Value = texts.Columns[BrokerTemplateTexts.ColKind];
        Header(help.Cell(row++, 1));
        var firstKind = row;
        foreach (var kind in kinds)
        {
            help.Cell(row, 1).Value = texts.Kinds[kind];
            help.Cell(row++, 2).Value = texts.KindHelp.GetValueOrDefault(kind, string.Empty);
        }

        var validation = data.Range(2, Column(BrokerTemplateTexts.ColKind), LastDataRow, Column(BrokerTemplateTexts.ColKind)).CreateDataValidation();
        validation.List(help.Range(firstKind, 1, row - 1, 1), true);
        validation.ErrorMessage = texts.InvalidKind;

        row++;
        help.Cell(row, 1).Value = texts.ExamplesTitle;
        help.Cell(row++, 1).Style.Font.Bold = true;
        foreach (var e in BrokerTemplateTexts.Examples)
        {
            var date = DateOnly.Parse(e.Date, CultureInfo.InvariantCulture).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            var parts = new[]
            {
                (BrokerTemplateTexts.ColTicker, e.Ticker),
                (BrokerTemplateTexts.ColQuantity, Text(e.Quantity)),
                (BrokerTemplateTexts.ColTotal, Text(e.Total)),
                (BrokerTemplateTexts.ColFees, Text(e.Fees)),
                (BrokerTemplateTexts.ColResult, Text(e.Result)),
                (BrokerTemplateTexts.ColGross, Text(e.Gross)),
                (BrokerTemplateTexts.ColTax, Text(e.Tax)),
            };
            help.Cell(row, 1).Value = $"{date} · {texts.Kinds[e.Kind]}";
            help.Cell(row++, 2).Value = string.Join(" · ", parts.Where(p => p.Item2.Length > 0).Select(p => $"{texts.Columns[p.Item1]}: {p.Item2}"));
        }

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return new BrokerTemplateFile(output.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{texts.FileName}.xlsx");

        string Text(decimal? value) => value?.ToString("0.##", CultureInfo.GetCultureInfo(texts.Lang)) ?? string.Empty;
    }

    private static void Header(IXLCell cell)
    {
        cell.Style.Font.Bold = true;
        cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F5E9");
        cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
    }
}
