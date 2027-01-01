using Andor.Assets.Contracts;

namespace Andor.Assets.Application.Import;

/// <summary>A filled Lemven template, in any of the three languages and with its columns in any order.</summary>
public static class TemplateRowsReader
{
    public const string Source = "template";
    private const int HeaderSearchRows = 5;

    private static readonly Dictionary<string, string> Headers = Vocabulary(t => t.Columns);
    private static readonly Dictionary<string, string> Kinds = Vocabulary(t => t.Kinds);

    private static Dictionary<string, string> Vocabulary(Func<BrokerTemplateTexts, IReadOnlyDictionary<string, string>> pick)
    {
        var words = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, label) in BrokerTemplateTexts.All.SelectMany(pick))
        {
            words[ImportValues.Fold(label)] = key;
        }

        return words;
    }

    public static FileReading? TryRead(IReadOnlyList<TableRow> table)
    {
        for (var i = 0; i < Math.Min(HeaderSearchRows, table.Count); i++)
        {
            var columns = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var c = 0; c < table[i].Cells.Count; c++)
            {
                if (Headers.TryGetValue(ImportValues.Fold(table[i].Cells[c].Text), out var key))
                {
                    _ = columns.TryAdd(key, c);
                }
            }

            if (BrokerTemplateTexts.RequiredColumns.All(columns.ContainsKey))
            {
                return Read(table.Skip(i + 1).ToList(), columns);
            }
        }

        return null;
    }

    private static FileReading Read(List<TableRow> rows, Dictionary<string, int> columns)
    {
        int? Column(string key) => columns.TryGetValue(key, out var c) ? c : null;
        var numeric = new[] { BrokerTemplateTexts.ColQuantity, BrokerTemplateTexts.ColTotal, BrokerTemplateTexts.ColFees, BrokerTemplateTexts.ColResult,
                BrokerTemplateTexts.ColGross, BrokerTemplateTexts.ColTax }
            .Select(Column).OfType<int>().ToList();
        var separator = ImportValues.DecimalSeparator(
            rows.SelectMany(r => numeric.Select(c => r.Cell(c))).Where(c => c.Number is null).Select(c => c.Text), ',');

        var read = new List<ReadRow>();
        foreach (var row in rows.Where(r => r.Cells.Any(c => !c.IsEmpty)))
        {
            var kindText = ImportValues.Fold(row.Cell(Column(BrokerTemplateTexts.ColKind)).Text);
            var date = ImportValues.DateOf(row.Cell(Column(BrokerTemplateTexts.ColDate)), "dmy");
            read.Add(RowFactory.Create(new RawRow(
                row.Line,
                Kinds.GetValueOrDefault(kindText, string.Empty),
                date,
                row.Cell(Column(BrokerTemplateTexts.ColTicker)).Text,
                row.Cell(Column(BrokerTemplateTexts.ColName)).Text,
                row.Cell(Column(BrokerTemplateTexts.ColIsin)).Text,
                ImportValues.Number(row.Cell(Column(BrokerTemplateTexts.ColQuantity)), separator),
                ImportValues.Number(row.Cell(Column(BrokerTemplateTexts.ColTotal)), separator),
                ImportValues.Number(row.Cell(Column(BrokerTemplateTexts.ColFees)), separator) ?? 0m,
                ImportValues.Number(row.Cell(Column(BrokerTemplateTexts.ColResult)), separator),
                Gross: ImportValues.Number(row.Cell(Column(BrokerTemplateTexts.ColGross)), separator),
                Tax: ImportValues.Number(row.Cell(Column(BrokerTemplateTexts.ColTax)), separator))));
        }

        return new FileReading(Source, ImportValues.WithContentKeys(read), []);
    }
}

/// <summary>The file of a broker: the AI said where the columns are and what the row types mean; the values are read here, by code.</summary>
public static class MappedRowsReader
{
    public const string Source = "ai";

    /// <summary>Answers of the AI that are not row types of the template.</summary>
    public const string Ignore = "ignore";
    public const string TradeBySign = "trade-by-sign";
    public const string TransferBySign = "transfer-by-sign";

    private const int MaxIdLength = 60;

    public static FileReading Read(IReadOnlyList<TableRow> table, BrokerColumnMapping mapping, string currency)
    {
        var separator = mapping.DecimalSeparator == "," ? ',' : '.';
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kind in mapping.Kinds)
        {
            kinds[ImportValues.Fold(kind.Value)] = kind.Kind;
        }

        var rows = new List<ReadRow>();
        var skipped = new List<(int, string)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in table.Where(r => r.Line > mapping.HeaderLine && r.Cells.Any(c => !c.IsEmpty)))
        {
            var quantity = ImportValues.Number(row.Cell(mapping.Quantity), separator);
            var (total, stated) = TotalOf(row, mapping, currency, separator);
            var kindText = row.Cell(mapping.Kind).Text;
            var answer = mapping.Kind is null ? TradeBySign : kinds.GetValueOrDefault(ImportValues.Fold(kindText));
            if (KindOf(answer, quantity, total) is not { } kind)
            {
                skipped.Add((row.Line, string.IsNullOrWhiteSpace(kindText) ? row.RawText : kindText.Trim()));
                continue;
            }

            var fees = 0m;
            var wrongCurrency = false;
            foreach (var fee in mapping.Fees)
            {
                if (ImportValues.Number(row.Cell(fee.Column), separator) is { } charge && charge != 0m)
                {
                    fees += Math.Abs(charge);
                    wrongCurrency |= !SameCurrency(row.Cell(fee.Currency).Text, currency);
                }
            }

            var includesFees = mapping.TotalIncludesFees;
            if (total is null && quantity is { } q && PriceOf(row, mapping, currency, separator) is { } price)
            {
                total = Math.Round(Math.Abs(q * price.Value), 2);
                includesFees = false;
                stated = price.Currency;
            }

            var date = ImportValues.DateOf(row.Cell(mapping.Date), mapping.DateOrder);
            var time = mapping.Time is { } t && t != mapping.Date ? TimeIn(row.Cell(t)) : null;
            var hasTime = time is not null || date is { TimeOfDay.Ticks: > 0 };
            var (gross, _) = DividendAmount(row, mapping, mapping.Gross, currency, separator);
            var (tax, taxNote) = DividendAmount(row, mapping, mapping.Taxes, currency, separator);
            var id = row.Cell(mapping.Id).Text.Trim();
            rows.Add(RowFactory.Create(
                new RawRow(
                    row.Line,
                    kind,
                    time is { } clock ? date?.Date + clock : date,
                    row.Cell(mapping.Ticker).Text,
                    row.Cell(mapping.Name).Text,
                    row.Cell(mapping.Isin).Text,
                    quantity,
                    RowFactory.WithFees(kind, total, fees, includesFees),
                    fees,
                    ImportValues.Number(row.Cell(mapping.Result), separator),
                    hasTime,
                    gross,
                    tax is { } withheld ? Math.Abs(withheld) : null,
                    taxNote),
                wrongCurrency || !SameCurrency(stated, currency),
                // an id that repeats is of something else (an order, an account): those rows go by their content
                id.Length is > 0 and <= MaxIdLength && ids.Add(id) ? $"id:{id}" : string.Empty));
        }

        return new FileReading(Source, ImportValues.WithContentKeys(rows), skipped);
    }

    private static string? KindOf(string? answer, decimal? quantity, decimal? total) => answer switch
    {
        TradeBySign when quantity is { } q && q != 0m => q < 0m ? BrokerRowKinds.Sell : BrokerRowKinds.Buy,
        TransferBySign when total is { } t && t != 0m => t < 0m ? BrokerRowKinds.Withdrawal : BrokerRowKinds.Deposit,
        { } kind when BrokerRowKinds.All.Contains(kind) => kind,
        _ => null,
    };

    /// <summary>A file can state the total in more than one currency: the one of the account is preferred.</summary>
    private static (decimal? Total, string? Currency) TotalOf(TableRow row, BrokerColumnMapping mapping, string currency, char separator)
    {
        var filled = mapping.Totals
            .Select(t => (Value: ImportValues.Number(row.Cell(t.Column), separator), Currency: row.Cell(t.Currency).Text))
            .Where(t => t.Value is not null)
            .ToList();
        var own = filled.FindIndex(t => SameCurrency(t.Currency, currency));
        return filled.Count == 0 ? (null, null) : filled[Math.Max(own, 0)];
    }

    /// <summary>Price of one share, in the account's currency when the file has the exchange rate.</summary>
    private static (decimal Value, string? Currency)? PriceOf(TableRow row, BrokerColumnMapping mapping, string currency, char separator)
    {
        if (ImportValues.Number(row.Cell(mapping.Price), separator) is not { } price)
        {
            return null;
        }

        return InAccountCurrency(price, row.Cell(mapping.PriceCurrency).Text.Trim(), row, mapping, currency, separator);
    }

    private static (decimal Value, string? Currency) InAccountCurrency(
        decimal value, string stated, TableRow row, BrokerColumnMapping mapping, string currency, char separator)
    {
        // some exchanges quote in cents: GBX or GBp is a penny
        (value, stated) = stated switch
        {
            "GBX" or "GBp" => (value / 100m, "GBP"),
            "ZAc" or "ZAC" => (value / 100m, "ZAR"),
            _ => (value, stated),
        };
        if (!SameCurrency(stated, currency) && ImportValues.Number(row.Cell(mapping.ExchangeRate), separator) is { } rate && rate > 0m)
        {
            return (mapping.RateDivides ? value / rate : value * rate, currency);
        }

        return (value, stated);
    }

    /// <summary>
    /// Gross amount or tax of a dividend, in the account's currency. When the file has it only in another currency and no rate,
    /// the value stays empty and the text goes along, for the person to convert.
    /// </summary>
    private static (decimal? Value, string? Note) DividendAmount(
        TableRow row, BrokerColumnMapping mapping, IReadOnlyList<BrokerAmountColumn> columns, string currency, char separator)
    {
        string? note = null;
        foreach (var column in columns)
        {
            if (ImportValues.Number(row.Cell(column.Column), separator) is not { } raw)
            {
                continue;
            }

            var (value, stated) = InAccountCurrency(raw, row.Cell(column.Currency).Text.Trim(), row, mapping, currency, separator);
            if (raw == 0m || SameCurrency(stated, currency))
            {
                return (value, null);
            }

            note ??= RowFactory.TaxNote(value, stated);
        }

        return (null, note);
    }

    private static bool SameCurrency(string? stated, string currency)
        => string.IsNullOrWhiteSpace(stated) || string.Equals(stated.Trim(), currency, StringComparison.OrdinalIgnoreCase);

    private static TimeSpan? TimeIn(TableCell cell) => cell.Date?.TimeOfDay ?? ImportValues.TimeOf(cell.Text);

    /// <summary>Rows the AI read from a PDF or an image.</summary>
    public static FileReading Read(IReadOnlyList<BrokerDocumentRow> document, string currency)
    {
        var rows = new List<ReadRow>();
        var skipped = new List<(int, string)>();
        for (var i = 0; i < document.Count; i++)
        {
            var d = document[i];
            var kind = d.Kind ?? string.Empty;
            if (!BrokerRowKinds.All.Contains(kind))
            {
                skipped.Add((i + 1, string.Join(" | ", new[] { d.Date, d.Ticker, d.Name }.Where(x => !string.IsNullOrWhiteSpace(x)))));
                continue;
            }

            var date = ImportValues.DateOf(d.Date, "ymd");
            var time = ImportValues.TimeOf(d.Time);
            var foreign = !SameCurrency(d.TaxCurrency, currency);
            rows.Add(RowFactory.Create(
                new RawRow(i + 1, kind, time is { } t ? date?.Date + t : date, d.Ticker, d.Name, d.Isin, d.Quantity, d.Total,
                    Math.Abs(d.Fees ?? 0m), d.Result, time is not null,
                    foreign ? null : d.Gross,
                    foreign || d.Tax is null ? null : Math.Abs(d.Tax.Value),
                    foreign && d.Tax is { } tax ? RowFactory.TaxNote(tax, d.TaxCurrency) : null),
                !SameCurrency(d.Currency, currency)));
        }

        return new FileReading(Source, ImportValues.WithContentKeys(rows), skipped);
    }
}

public sealed record RawRow(
    int Line,
    string Kind,
    DateTime? Date,
    string? Ticker,
    string? Name,
    string? Isin,
    decimal? Quantity,
    decimal? Total,
    decimal Fees,
    decimal? Result,
    bool HasTime = false,
    decimal? Gross = null,
    decimal? Tax = null,
    string? TaxNote = null);

public static class RowFactory
{
    /// <summary>The template's total has the fees in it: added to what a buy costs, taken from what a sale pays.</summary>
    public static decimal? WithFees(string kind, decimal? total, decimal fees, bool includesFees)
    {
        if (total is not { } value || includesFees || fees == 0m)
        {
            return total;
        }

        return kind switch
        {
            BrokerRowKinds.Buy => Math.Abs(value) + fees,
            BrokerRowKinds.Sell => Math.Abs(value) - fees,
            _ => value,
        };
    }

    public static string TaxNote(decimal value, string? currency)
        => FormattableString.Invariant($"{Math.Abs(value):0.00##} {currency}");

    public static ReadRow Create(RawRow raw, bool wrongCurrency = false, string key = "")
    {
        var isTrade = BrokerRowKinds.IsTrade(raw.Kind);
        var isDividend = raw.Kind == BrokerRowKinds.Dividend;
        var isin = ImportValues.Clean(raw.Isin)?.ToUpperInvariant();
        if (isin?.Length != 12)
        {
            isin = null;
        }

        var name = Clip(ImportValues.Clean(raw.Name), Domain.Holding.MaxNameLength);
        var ticker = ImportValues.Clean(raw.Ticker)?.ToUpperInvariant();
        if (ticker is null && isTrade)
        {
            ticker = isin ?? Clip(name?.ToUpperInvariant(), Domain.Holding.MaxTickerLength)?.Trim();
        }

        var total = raw.Total;
        if (total is { } value && raw.Kind is (BrokerRowKinds.Buy or BrokerRowKinds.Sell))
        {
            total = Math.Abs(value); // some files write what was paid as negative
        }

        var row = new BrokerImportRow(
            key,
            raw.Kind,
            raw.Date is { } date ? DateOnly.FromDateTime(date) : null,
            raw.HasTime ? raw.Date : null,
            ticker,
            name,
            isin,
            isTrade && raw.Quantity is { } quantity ? Math.Abs(quantity) : null,
            total,
            isTrade ? raw.Fees : 0m,
            raw.Kind == BrokerRowKinds.Sell ? raw.Result : null,
            isDividend ? raw.Gross : null,
            isDividend ? raw.Tax : null,
            isDividend ? raw.TaxNote : null);
        return new ReadRow(raw.Line, row, wrongCurrency ? [BrokerRowValidator.FieldCurrency] : []);
    }

    private static string? Clip(string? text, int max) => text is { } t && t.Length > max ? t[..max] : text;
}
