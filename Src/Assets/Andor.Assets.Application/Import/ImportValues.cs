using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Andor.Assets.Contracts;

namespace Andor.Assets.Application.Import;

/// <summary>Reading of the texts of a file: names, numbers and dates, and the identity of a row.</summary>
public static class ImportValues
{
    /// <summary>Lower case, no accents, single spaces.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }

            if (space)
            {
                _ = builder.Append(' ');
                space = false;
            }

            _ = builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    /// <summary>
    /// The decimal separator a file uses. "1.234" alone is ambiguous, so the other numbers of the file decide:
    /// "0,5" or "1.234,56" say comma. <paramref name="fallback"/> when nothing tells.
    /// </summary>
    public static char DecimalSeparator(IEnumerable<string> numbers, char fallback)
    {
        var comma = 0;
        var point = 0;
        foreach (var text in numbers)
        {
            var lastComma = text.LastIndexOf(',');
            var lastPoint = text.LastIndexOf('.');
            if (lastComma < 0 && lastPoint < 0)
            {
                continue;
            }

            var last = Math.Max(lastComma, lastPoint);
            var both = lastComma >= 0 && lastPoint >= 0;
            var single = text.Count(c => c == text[last]) == 1;
            var decimals = text[(last + 1)..].Count(char.IsDigit);
            var leadingZero = text[..last].Trim().TrimStart('-', '+') is "0" or "";
            if (both || (single && (decimals != 3 || leadingZero)))
            {
                if (text[last] == ',') comma++;
                else point++;
            }
        }

        return comma == point ? fallback : comma > point ? ',' : '.';
    }

    public static decimal? Number(TableCell cell, char decimalSeparator)
        => cell.Number ?? Number(cell.Text, decimalSeparator);

    public static decimal? Number(string? text, char decimalSeparator)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim().Replace('\u2212', '-');
        var negative = trimmed.StartsWith('(') && trimmed.EndsWith(')');
        var kept = new StringBuilder(trimmed.Length);
        foreach (var c in trimmed)
        {
            if (char.IsAsciiDigit(c) || c is '-' or '+' or 'E' or 'e')
            {
                _ = kept.Append(c);
            }
            else if (c == decimalSeparator)
            {
                _ = kept.Append('.');
            }
            else if (char.IsLetter(c))
            {
                // a currency around the number is fine ("EUR 10"), a word is not a number
                if (!IsCurrencyWord(trimmed, c))
                {
                    return null;
                }
            }
        }

        return decimal.TryParse(kept.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? negative ? -Math.Abs(value) : value
            : null;
    }

    private static bool IsCurrencyWord(string text, char letter)
    {
        var word = new string(text.Where(char.IsLetter).ToArray());
        return word.Length <= 3 && word.Contains(letter);
    }

    /// <summary><paramref name="order"/>: dmy, mdy or ymd. A date that starts with the year is always read as such.</summary>
    public static DateTime? DateOf(TableCell cell, string order)
        => cell.Date ?? DateOf(cell.Text, order);

    public static DateTime? DateOf(string? text, string order)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (trimmed.Length >= 10 && trimmed[..4].All(char.IsAsciiDigit))
        {
            return DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var iso)
                ? DateTime.SpecifyKind(iso.UtcDateTime, DateTimeKind.Unspecified)
                : null;
        }

        var parts = trimmed.Split([' ', 'T'], 2, StringSplitOptions.RemoveEmptyEntries);
        var numbers = parts[0].Split('/', '-', '.');
        if (numbers.Length != 3 || !numbers.All(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            return null;
        }

        var values = numbers.Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        var (day, month, year) = order == "mdy" ? (values[1], values[0], values[2]) : (values[0], values[1], values[2]);
        year = year < 100 ? 2000 + year : year;
        if (year is < 1950 or > 2100 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return null;
        }

        var date = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        return parts.Length > 1 && TimeOf(parts[1]) is { } time ? date + time : date;
    }

    public static TimeSpan? TimeOf(string? text)
        => TimeOnly.TryParse(text?.Trim(), CultureInfo.InvariantCulture, out var time) ? time.ToTimeSpan() : null;

    public static string? Clean(string? text)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// Identity of rows whose file has none: their content, plus a counter for equal rows of the same file. The same file
    /// sent again, or another one that covers the same days, gives the same keys.
    /// </summary>
    public static IReadOnlyList<ReadRow> WithContentKeys(IEnumerable<ReadRow> rows)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var keyed = new List<ReadRow>();
        foreach (var read in rows)
        {
            if (read.Row.Key.Length > 0)
            {
                keyed.Add(read);
                continue;
            }

            var r = read.Row;
            var content = string.Create(CultureInfo.InvariantCulture,
                $"{r.Kind}|{r.Date:yyyy-MM-dd}|{r.ExecutedAt:HH:mm:ss}|{Fold(r.Isin ?? r.Ticker ?? r.Name)}|{Plain(r.Quantity)}|{Plain(r.Total)}|{Plain(r.Fees)}");
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))[..40];
            var count = seen.GetValueOrDefault(hash) + 1;
            seen[hash] = count;
            keyed.Add(read with { Row = r with { Key = $"row:{hash}:{count}" } });
        }

        return keyed;
    }

    private static string Plain(decimal? value)
        => value is { } v ? (v / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture) : string.Empty;
}

/// <summary>What a row needs before it can be saved. The same rule serves the preview and the confirmation.</summary>
public static class BrokerRowValidator
{
    public const string FieldKind = "kind";
    public const string FieldDate = "date";
    public const string FieldTicker = "ticker";
    public const string FieldQuantity = "quantity";
    public const string FieldTotal = "total";
    public const string FieldFees = "fees";
    public const string FieldCurrency = "currency";
    public const string FieldTax = "tax";

    private const decimal MaxAmount = 1_000_000_000_000m;

    public static List<string> Check(BrokerImportRow row, DateOnly today)
    {
        var errors = new List<string>();
        if (!BrokerRowKinds.All.Contains(row.Kind))
        {
            errors.Add(FieldKind);
            return errors;
        }

        if (row.Date is not { } date || date.Year < 1950 || date > today.AddDays(1))
        {
            errors.Add(FieldDate);
        }

        if (BrokerRowKinds.IsTrade(row.Kind))
        {
            if (string.IsNullOrWhiteSpace(row.Ticker) || row.Ticker.Trim().Length > Domain.Holding.MaxTickerLength)
            {
                errors.Add(FieldTicker);
            }

            if (row.Quantity is not { } quantity || decimal.Round(quantity, Domain.HoldingTrade.QuantityDecimals) <= 0m || quantity > MaxAmount)
            {
                errors.Add(FieldQuantity);
            }
        }

        var needsTotal = row.Kind is not (BrokerRowKinds.Split or BrokerRowKinds.Bonus);
        var unsigned = row.Kind is BrokerRowKinds.Buy or BrokerRowKinds.Sell;
        if (needsTotal && (row.Total is not { } total || Math.Abs(total) > MaxAmount || (unsigned && total < 0m)))
        {
            errors.Add(FieldTotal);
        }

        if (row.Fees < 0m || (row.Kind == BrokerRowKinds.Buy && row.Total is { } paid && row.Fees > paid))
        {
            errors.Add(FieldFees);
        }

        if (row.Tax is < 0m or > MaxAmount || Math.Abs(row.Gross ?? 0m) > MaxAmount)
        {
            errors.Add(FieldTax);
        }

        if (errors.Count == 0 && BrokerRowKinds.IsTrade(row.Kind) && PriceOf(row) > MaxAmount)
        {
            errors.Add(FieldQuantity);
        }

        return errors;
    }

    /// <summary>Price of one share in the broker's currency, without the fees that the total includes.</summary>
    public static decimal PriceOf(BrokerImportRow row) => row.Kind switch
    {
        BrokerRowKinds.Buy => ((row.Total ?? 0m) - row.Fees) / row.Quantity!.Value,
        BrokerRowKinds.Sell => ((row.Total ?? 0m) + row.Fees) / row.Quantity!.Value,
        _ => 0m,
    };
}
