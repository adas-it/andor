using System.Globalization;
using Andor.Assets.Application.Import;
using Andor.Assets.Application.Tax;
using Andor.Assets.Contracts;
using ClosedXML.Excel;

namespace Andor.Assets.Infrastructure;

/// <summary>The tax summary as a workbook, with the columns in the order of the tax form.</summary>
public sealed class TaxWorkbookWriter : ITaxWorkbookWriter
{
    private const string Money = "#,##0.00";
    private const string Day = "dd/mm/yyyy";

    private sealed record Column<T>(string Title, Func<T, XLCellValue> Value, string? Format = null, bool Sum = false);

    private sealed record Sale(TaxBrokerOutput Broker, TaxSaleOutput Row);

    private sealed record Payment(TaxBrokerOutput Broker, TaxDividendOutput Row);

    private sealed record Income(string Country, int? Number, string Code, string? Payer, decimal Gross, decimal ForeignTax, decimal PortugueseTax);

    private sealed record Check(string Broker, string Kind, string Asset, DateOnly? Date, string Problem, bool LeftOut);

    public BrokerTemplateFile Write(TaxSummaryTexts texts, TaxSummaryOutput summary)
    {
        var sales = summary.Brokers.SelectMany(b => b.Sales.Select(s => new Sale(b, s))).ToList();
        var payments = summary.Brokers.SelectMany(b => b.Dividends.Select(d => new Payment(b, d))).ToList();
        var complete = sales.Where(s => s.Row.PurchaseDate is not null).ToList();

        using var workbook = new XLWorkbook();
        Sheet(workbook, texts, summary.Year, texts.SalesSheet, complete.Where(s => !s.Row.Domestic).ToList(), SaleColumns(texts));
        Sheet(workbook, texts, summary.Year, texts.DividendsSheet,
            payments.Where(p => p.Row is { Domestic: false, Gross: not null })
                .GroupBy(p => (p.Row.Country, p.Row.CountryNumber, p.Row.Code, p.Row.PayerTaxId))
                .Select(g => new Income(g.Key.Country ?? string.Empty, g.Key.CountryNumber, g.Key.Code, g.Key.PayerTaxId,
                    g.Sum(p => p.Row.Gross ?? 0m), g.Sum(p => p.Row.ForeignTax ?? 0m), g.Sum(p => p.Row.PortugueseTax ?? 0m)))
                .OrderBy(i => i.Country, StringComparer.Ordinal)
                .ThenBy(i => i.Code, StringComparer.Ordinal)
                .ToList(),
            [
                new(texts.Code, i => i.Code),
                new(texts.CountryCode, i => i.Number),
                new(texts.Country, i => i.Country),
                new(texts.Gross, i => i.Gross, Money, true),
                new(texts.ForeignTax, i => i.ForeignTax, Money, true),
                new(texts.PortugueseTax, i => i.PortugueseTax, Money, true),
                new(texts.Payer, i => i.Payer),
            ]);
        Sheet(workbook, texts, summary.Year, texts.PaymentsSheet, payments,
        [
            new(texts.Date, p => Date(p.Row.Date), Day),
            new(texts.Broker, p => p.Broker.Name),
            new(texts.Asset, p => Asset(p.Row.Ticker, p.Row.Name)),
            new("ISIN", p => p.Row.Isin),
            new(texts.Country, p => p.Row.Country),
            new(texts.Code, p => p.Row.Code),
            new(texts.Net, p => p.Row.Net, Money, true),
            new(texts.Gross, p => p.Row.Gross, Money, true),
            new(texts.ForeignTax, p => p.Row.ForeignTax is { } tax ? tax : p.Row.TaxNote, Money, true),
            new(texts.PortugueseTax, p => p.Row.PortugueseTax, Money, true),
        ]);
        var domestic = complete.Where(s => s.Row.Domestic).ToList();
        if (domestic.Count > 0)
        {
            Sheet(workbook, texts, summary.Year, texts.DomesticSheet, domestic, SaleColumns(texts));
        }

        Sheet(workbook, texts, summary.Year, texts.ReviewSheet, Checks(texts, summary, sales, payments).ToList(),
        [
            new(texts.Broker, c => c.Broker),
            new(texts.Kind, c => c.Kind),
            new(texts.Asset, c => c.Asset),
            new(texts.Date, c => c.Date is { } date ? Date(date) : Blank.Value, Day),
            new(texts.Problem, c => c.Problem),
            new(texts.LeftOut, c => c.LeftOut ? texts.Yes : string.Empty),
        ]);

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return new BrokerTemplateFile(output.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            string.Create(CultureInfo.InvariantCulture, $"{texts.FileName}-{summary.Year}.xlsx"));
    }

    private static List<Column<Sale>> SaleColumns(TaxSummaryTexts texts) =>
    [
        new(texts.CountryCode, s => s.Row.CountryNumber),
        new(texts.Code, s => s.Row.Code),
        new(texts.SaleYear, s => s.Row.SaleDate.Year),
        new(texts.SaleMonth, s => s.Row.SaleDate.Month),
        new(texts.SaleDay, s => s.Row.SaleDate.Day),
        new(texts.SaleValue, s => s.Row.SaleValue, Money, true),
        new(texts.BuyYear, s => s.Row.PurchaseDate?.Year),
        new(texts.BuyMonth, s => s.Row.PurchaseDate?.Month),
        new(texts.BuyDay, s => s.Row.PurchaseDate?.Day),
        new(texts.BuyValue, s => s.Row.PurchaseValue, Money, true),
        new(texts.Expenses, s => s.Row.Expenses, Money, true),
        new(texts.ForeignTax, _ => Blank.Value, Money, true),
        new(texts.Counterparty, s => s.Broker.CountryNumber),
        new(texts.Listed, s => s.Row.Listed ? texts.Yes : texts.No),
        new(texts.Asset, s => Asset(s.Row.Ticker, s.Row.Name)),
        new("ISIN", s => s.Row.Isin),
        new(texts.Country, s => s.Row.Country),
        new(texts.Broker, s => s.Broker.Name),
        new(texts.Quantity, s => s.Row.Quantity, "0.########"),
        new(texts.Gain, s => s.Row.Gain, Money, true),
    ];

    private static IEnumerable<Check> Checks(TaxSummaryTexts texts, TaxSummaryOutput summary, List<Sale> sales, List<Payment> payments)
    {
        foreach (var broker in summary.Brokers)
        {
            if (!broker.Supported)
            {
                yield return new Check(broker.Name, string.Empty, string.Empty, null, texts.Warnings[TaxWarnings.OtherCurrency], true);
            }
            else if (broker.Country is null && broker.Sales.Count > 0)
            {
                yield return new Check(broker.Name, string.Empty, string.Empty, null, texts.Warnings[TaxWarnings.NoBrokerCountry], false);
            }

            if (broker.HasInterest)
            {
                yield return new Check(broker.Name, string.Empty, string.Empty, null, texts.Warnings[TaxWarnings.Interest], true);
            }
        }

        foreach (var (broker, row) in sales.Where(s => s.Row.Warnings.Count > 0))
        {
            yield return new Check(broker.Name, texts.Sale, Asset(row.Ticker, row.Name), row.SaleDate, Problems(texts, row.Warnings),
                row.PurchaseDate is null);
        }

        foreach (var (broker, row) in payments.Where(p => p.Row.Warnings.Count > 0))
        {
            yield return new Check(broker.Name, texts.Dividend, Asset(row.Ticker, row.Name), row.Date, Problems(texts, row.Warnings), row.Gross is null);
        }
    }

    private static string Problems(TaxSummaryTexts texts, IReadOnlyList<string> warnings) => string.Join(". ", warnings.Select(w => texts.Warnings[w]));

    private static string Asset(string ticker, string name) => name.Length == 0 || name == ticker ? ticker : $"{ticker} · {name}";

    private static DateTime Date(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private static void Sheet<T>(XLWorkbook workbook, TaxSummaryTexts texts, int year, string name, List<T> rows, List<Column<T>> columns)
    {
        const int header = 4;
        var sheet = workbook.AddWorksheet(name);
        sheet.Cell(1, 1).Value = string.Create(CultureInfo.InvariantCulture, $"{texts.Title} {year}");
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;
        var notice = sheet.Range(2, 1, 2, columns.Count).Merge();
        notice.Value = texts.Notice;
        notice.Style.Alignment.WrapText = true;
        notice.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        sheet.Row(2).Height = 48;

        for (var c = 0; c < columns.Count; c++)
        {
            var column = columns[c];
            var title = sheet.Cell(header, c + 1);
            title.Value = column.Title;
            title.Style.Font.Bold = true;
            title.Style.Alignment.WrapText = true;
            title.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F5E9");
            title.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            sheet.Column(c + 1).Width = column.Title == texts.Asset || column.Title == texts.Problem ? 40 : 16;
            for (var r = 0; r < rows.Count; r++)
            {
                var cell = sheet.Cell(header + 1 + r, c + 1);
                cell.Value = column.Value(rows[r]);
                if (column.Format is not null)
                {
                    cell.Style.NumberFormat.Format = column.Format;
                }
            }

            if (column.Sum && rows.Count > 0)
            {
                // a formula, so that the total follows what the person corrects in the sheet
                var total = sheet.Cell(header + 1 + rows.Count, c + 1);
                total.FormulaA1 = $"SUM({sheet.Range(header + 1, c + 1, header + rows.Count, c + 1).RangeAddress.ToStringRelative()})";
                total.Style.NumberFormat.Format = Money;
                total.Style.Font.Bold = true;
            }
        }

        if (rows.Count > 0 && columns.Exists(c => c.Sum))
        {
            sheet.Cell(header + 1 + rows.Count, 1).Value = texts.Total;
            sheet.Cell(header + 1 + rows.Count, 1).Style.Font.Bold = true;
        }

        sheet.SheetView.FreezeRows(header);
    }
}
