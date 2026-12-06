using ClosedXML.Excel;

namespace Andor.Accounts.Infrastructure.Import;

/// <summary>
/// Builds the base template of one language: data sheet (translated headers, teal header, frozen row, filter, widths,
/// "required" comments, static validations), instructions with the examples, and the empty "Lists" sheet. The account
/// lists are injected later by <see cref="ImportTemplateService"/>. Used by <c>tools/ImportTemplateGenerator</c>.
/// </summary>
public static class BaseTemplateBuilder
{
    public const int FirstDataRow = 2;
    public const int LastDataRow = 501;

    /// <summary>Marker of the cell the account line ("Conta: … · Moeda: …") goes into.</summary>
    public const string AccountLineMarker = "{{ACCOUNT_LINE}}";

    public static readonly XLColor Teal = XLColor.FromHtml("#00897B");

    private static readonly Dictionary<string, double> Widths = new()
    {
        [ImportTexts.ColumnDate] = 13,
        [ImportTexts.ColumnName] = 30,
        [ImportTexts.ColumnValue] = 13,
        [ImportTexts.ColumnType] = 12,
        [ImportTexts.ColumnCategory] = 22,
        [ImportTexts.ColumnSubCategory] = 22,
        [ImportTexts.ColumnPayment] = 24,
        [ImportTexts.ColumnStatus] = 12,
        [ImportTexts.ColumnDescription] = 36,
    };

    public static int ColumnNumber(string key) => Array.IndexOf(ImportTexts.ColumnOrder, key) + 1;

    public static XLWorkbook Build(ImportTexts texts)
    {
        var workbook = new XLWorkbook();
        BuildData(workbook.AddWorksheet(texts.Sheets.Data), texts);
        BuildInstructions(workbook.AddWorksheet(texts.Sheets.Instructions), texts);
        var lists = workbook.AddWorksheet(texts.Sheets.Lists);
        lists.Visibility = XLWorksheetVisibility.VeryHidden;
        workbook.Worksheet(1).SetTabActive();
        return workbook;
    }

    private static void BuildData(IXLWorksheet sheet, ImportTexts texts)
    {
        foreach (var key in ImportTexts.ColumnOrder)
        {
            var column = ColumnNumber(key);
            var cell = sheet.Cell(1, column);
            cell.Value = texts.Column(key);
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = Teal;
            if (ImportTexts.RequiredColumns.Contains(key))
            {
                _ = cell.CreateComment().AddText(texts.Required);
            }

            sheet.Column(column).Width = Widths[key];
        }

        sheet.SheetView.FreezeRows(1);
        _ = sheet.Range(1, 1, 1, ImportTexts.ColumnOrder.Length).SetAutoFilter();

        var date = sheet.Range(FirstDataRow, ColumnNumber(ImportTexts.ColumnDate), LastDataRow, ColumnNumber(ImportTexts.ColumnDate));
        date.Style.DateFormat.Format = "dd/mm/yyyy";
        var dateValidation = date.CreateDataValidation();
        dateValidation.Date.Between(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), new DateTime(2100, 12, 31, 0, 0, 0, DateTimeKind.Unspecified));
        Messages(dateValidation, texts, "date");

        var value = sheet.Range(FirstDataRow, ColumnNumber(ImportTexts.ColumnValue), LastDataRow, ColumnNumber(ImportTexts.ColumnValue));
        value.Style.NumberFormat.Format = "#,##0.00";
        var valueValidation = value.CreateDataValidation();
        valueValidation.Decimal.EqualOrGreaterThan(0.01);
        Messages(valueValidation, texts, "amount");

        var nameValidation = sheet.Range(FirstDataRow, ColumnNumber(ImportTexts.ColumnName), LastDataRow, ColumnNumber(ImportTexts.ColumnName))
            .CreateDataValidation();
        nameValidation.TextLength.EqualOrLessThan(120);
        Messages(nameValidation, texts, "name");

        var descriptionValidation = sheet.Range(FirstDataRow, ColumnNumber(ImportTexts.ColumnDescription), LastDataRow,
            ColumnNumber(ImportTexts.ColumnDescription)).CreateDataValidation();
        descriptionValidation.TextLength.EqualOrLessThan(500);
        Messages(descriptionValidation, texts, "description");
    }

    public static void Messages(IXLDataValidation validation, ImportTexts texts, string key)
    {
        validation.ShowErrorMessage = true;
        validation.ErrorStyle = XLErrorStyle.Stop;
        validation.ErrorTitle = texts.Validation.GetValueOrDefault("title", string.Empty);
        validation.ErrorMessage = texts.Validation.GetValueOrDefault(key, string.Empty);
    }

    private static void BuildInstructions(IXLWorksheet sheet, ImportTexts texts)
    {
        var i = texts.Instructions;
        var row = 1;
        sheet.Cell(row, 1).Value = i.Title;
        sheet.Cell(row, 1).Style.Font.Bold = true;
        sheet.Cell(row, 1).Style.Font.FontSize = 16;
        sheet.Cell(row, 1).Style.Font.FontColor = Teal;
        row++;
        sheet.Cell(row++, 1).Value = AccountLineMarker;
        row++;

        foreach (var step in i.Steps)
        {
            sheet.Cell(row++, 1).Value = step;
        }

        row++;
        sheet.Cell(row, 1).Value = i.ColumnsTitle;
        sheet.Cell(row++, 1).Style.Font.Bold = true;
        foreach (var key in ImportTexts.ColumnOrder)
        {
            sheet.Cell(row, 1).Value = texts.Column(key);
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row++, 2).Value = i.ColumnHelp.GetValueOrDefault(key, string.Empty);
        }

        row++;
        sheet.Cell(row, 1).Value = i.RulesTitle;
        sheet.Cell(row++, 1).Style.Font.Bold = true;
        foreach (var rule in i.Rules)
        {
            sheet.Cell(row++, 1).Value = "• " + rule;
        }

        row++;
        sheet.Cell(row, 1).Value = i.ExamplesTitle;
        sheet.Cell(row++, 1).Style.Font.Bold = true;
        for (var c = 0; c < ImportTexts.ColumnOrder.Length; c++)
        {
            var header = sheet.Cell(row, c + 1);
            header.Value = texts.Column(ImportTexts.ColumnOrder[c]);
            header.Style.Font.Bold = true;
            header.Style.Font.FontColor = XLColor.White;
            header.Style.Fill.BackgroundColor = Teal;
        }

        row++;
        foreach (var example in texts.Examples)
        {
            for (var c = 0; c < example.Count; c++)
            {
                sheet.Cell(row, c + 1).Value = example[c];
            }

            row++;
        }

        sheet.Column(1).Width = 26;
        sheet.Column(2).Width = 70;
        for (var c = 3; c <= ImportTexts.ColumnOrder.Length; c++)
        {
            sheet.Column(c).Width = 18;
        }
    }
}
