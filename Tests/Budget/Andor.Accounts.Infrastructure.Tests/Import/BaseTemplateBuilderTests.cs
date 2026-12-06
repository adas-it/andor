using Andor.Accounts.Infrastructure.Import;
using ClosedXML.Excel;

namespace Andor.Accounts.Infrastructure.Tests.Import;

/// <summary>The base spreadsheet the user downloads: translated headers, required marks, validations and instructions.</summary>
public class BaseTemplateBuilderTests
{
    public static TheoryData<string> Languages() => [.. ImportTexts.Languages];

    private static (XLWorkbook Workbook, ImportTexts Texts) Build(string lang)
    {
        var texts = ImportTexts.Embedded[lang];
        return (BaseTemplateBuilder.Build(texts), texts);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Workbook_HasTheDataInstructionsAndAHiddenListsSheet(string lang)
    {
        var (workbook, texts) = Build(lang);

        Assert.Equal([texts.Sheets.Data, texts.Sheets.Instructions, texts.Sheets.Lists],
            workbook.Worksheets.Select(w => w.Name).ToArray());
        Assert.Equal(XLWorksheetVisibility.VeryHidden, workbook.Worksheet(texts.Sheets.Lists).Visibility);
        Assert.Equal(XLWorksheetVisibility.Visible, workbook.Worksheet(texts.Sheets.Data).Visibility);
        Assert.True(workbook.Worksheet(texts.Sheets.Data).TabActive);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void DataSheet_HasTheTranslatedHeadersInColumnOrder(string lang)
    {
        var (workbook, texts) = Build(lang);
        var data = workbook.Worksheet(texts.Sheets.Data);

        foreach (var key in ImportTexts.ColumnOrder)
        {
            Assert.Equal(texts.Column(key), data.Cell(1, BaseTemplateBuilder.ColumnNumber(key)).GetString());
        }

        Assert.Equal(1, BaseTemplateBuilder.ColumnNumber(ImportTexts.ColumnDate));
        Assert.Equal(ImportTexts.ColumnOrder.Length, BaseTemplateBuilder.ColumnNumber(ImportTexts.ColumnDescription));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void OnlyTheRequiredColumnsCarryTheRequiredComment(string lang)
    {
        var (workbook, texts) = Build(lang);
        var data = workbook.Worksheet(texts.Sheets.Data);

        foreach (var key in ImportTexts.ColumnOrder)
        {
            var cell = data.Cell(1, BaseTemplateBuilder.ColumnNumber(key));
            Assert.Equal(ImportTexts.RequiredColumns.Contains(key), cell.HasComment);
            if (cell.HasComment)
            {
                Assert.Equal(texts.Required, cell.GetComment().Text);
            }
        }
    }

    [Fact]
    public void DataSheet_HasATealFrozenHeaderWithAFilter()
    {
        var (workbook, texts) = Build("en");
        var data = workbook.Worksheet(texts.Sheets.Data);
        var header = data.Cell(1, 1);

        Assert.Equal(BaseTemplateBuilder.Teal, header.Style.Fill.BackgroundColor);
        Assert.True(header.Style.Font.Bold);
        Assert.Equal(1, data.SheetView.SplitRow);
        Assert.NotNull(data.AutoFilter);
        Assert.True(data.AutoFilter.IsEnabled);
    }

    [Fact]
    public void DataSheet_ValidatesDateAmountNameAndDescriptionOfTheDataRows()
    {
        var (workbook, texts) = Build("en");
        var data = workbook.Worksheet(texts.Sheets.Data);

        var validations = data.DataValidations.ToList();

        Assert.Equal(4, validations.Count);
        var amount = validations.Single(v => v.AllowedValues == XLAllowedValues.Decimal);
        Assert.Equal("0.01", amount.Value);
        Assert.Equal(XLOperator.EqualOrGreaterThan, amount.Operator);
        Assert.True(amount.ShowErrorMessage);
        Assert.Equal(XLErrorStyle.Stop, amount.ErrorStyle);
        Assert.Equal(texts.Validation["amount"], amount.ErrorMessage);
        var date = validations.Single(v => v.AllowedValues == XLAllowedValues.Date);
        Assert.Equal(texts.Validation["title"], date.ErrorTitle);
        var lengths = validations.Where(v => v.AllowedValues == XLAllowedValues.TextLength).Select(v => v.Value).Order().ToArray();
        Assert.Equal(["120", "500"], lengths);
        Assert.All(validations, v => Assert.Contains(
            v.Ranges, r => r.RangeAddress.FirstAddress.RowNumber == BaseTemplateBuilder.FirstDataRow
                           && r.RangeAddress.LastAddress.RowNumber == BaseTemplateBuilder.LastDataRow));
    }

    [Fact]
    public void ValidationMessages_WithoutATranslation_AreEmptyInsteadOfFailing()
    {
        var workbook = new XLWorkbook();
        var validation = workbook.AddWorksheet("s").Range(2, 1, 5, 1).CreateDataValidation();

        BaseTemplateBuilder.Messages(validation, new ImportTexts(), "missing");

        Assert.True(validation.ShowErrorMessage);
        Assert.Equal(string.Empty, validation.ErrorTitle);
        Assert.Equal(string.Empty, validation.ErrorMessage);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void InstructionsSheet_HasTheAccountMarkerTheStepsAndTheExamples(string lang)
    {
        var (workbook, texts) = Build(lang);
        var sheet = workbook.Worksheet(texts.Sheets.Instructions);
        var cells = sheet.CellsUsed().ToList();

        Assert.Equal(texts.Instructions.Title, sheet.Cell(1, 1).GetString());
        Assert.Equal(BaseTemplateBuilder.AccountLineMarker, sheet.Cell(2, 1).GetString());
        Assert.Equal(1, cells.Count(c => c.GetString() == BaseTemplateBuilder.AccountLineMarker));
        foreach (var step in texts.Instructions.Steps)
        {
            Assert.Contains(cells, c => c.GetString() == step);
        }

        foreach (var rule in texts.Instructions.Rules)
        {
            Assert.Contains(cells, c => c.GetString() == "• " + rule);
        }

        foreach (var key in ImportTexts.ColumnOrder.Where(texts.Instructions.ColumnHelp.ContainsKey))
        {
            Assert.Contains(cells, c => c.GetString() == texts.Instructions.ColumnHelp[key]);
        }

        var examplesTitle = cells.Single(c => c.GetString() == texts.Instructions.ExamplesTitle);
        var firstExampleRow = examplesTitle.Address.RowNumber + 2;
        for (var e = 0; e < texts.Examples.Count; e++)
        {
            for (var c = 0; c < texts.Examples[e].Count; c++)
            {
                Assert.Equal(texts.Examples[e][c], sheet.Cell(firstExampleRow + e, c + 1).GetString());
            }
        }
    }
}
