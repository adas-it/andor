using System.Text.RegularExpressions;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Domain;

/// <summary>Countries by their two letters, with the ISO number that the Portuguese tax form (Tabela X) asks for.</summary>
public static class TaxCountries
{
    public const string Portugal = "PT";

    private const string Codes =
        "AD020AE784AF004AG028AI660AL008AM051AO024AQ010AR032AS016AT040AU036AW533AX248AZ031BA070BB052BD050BE056" +
        "BF854BG100BH048BI108BJ204BL652BM060BN096BO068BQ535BR076BS044BT064BV074BW072BY112BZ084CA124CC166CD180" +
        "CF140CG178CH756CI384CK184CL152CM120CN156CO170CR188CU192CV132CW531CX162CY196CZ203DE276DJ262DK208DM212" +
        "DO214DZ012EC218EE233EG818EH732ER232ES724ET231FI246FJ242FK238FM583FO234FR250GA266GB826GD308GE268GF254" +
        "GG831GH288GI292GL304GM270GN324GP312GQ226GR300GS239GT320GU316GW624GY328HK344HM334HN340HR191HT332HU348" +
        "ID360IE372IL376IM833IN356IO086IQ368IR364IS352IT380JE832JM388JO400JP392KE404KG417KH116KI296KM174KN659" +
        "KP408KR410KW414KY136KZ398LA418LB422LC662LI438LK144LR430LS426LT440LU442LV428LY434MA504MC492MD498ME499" +
        "MF663MG450MH584MK807ML466MM104MN496MO446MP580MQ474MR478MS500MT470MU480MV462MW454MX484MY458MZ508NA516" +
        "NC540NE562NF574NG566NI558NL528NO578NP524NR520NU570NZ554OM512PA591PE604PF258PG598PH608PK586PL616PM666" +
        "PN612PR630PS275PT620PW585PY600QA634RE638RO642RS688RU643RW646SA682SB090SC690SD729SE752SG702SH654SI705" +
        "SJ744SK703SL694SM674SN686SO706SR740SS728ST678SV222SX534SY760SZ748TC796TD148TF260TG768TH764TJ762TK772" +
        "TL626TM795TN788TO776TR792TT780TV798TW158TZ834UA804UG800UM581US840UY858UZ860VA336VC670VE862VG092VI850" +
        "VN704VU548WF876WS882YE887YT175ZA710ZM894ZW716";

    private static readonly Dictionary<string, int> Numbers = Enumerable.Range(0, Codes.Length / 5)
        .ToDictionary(i => Codes.Substring(i * 5, 2), i => int.Parse(Codes.AsSpan((i * 5) + 2, 3), System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);

    public static string? Normalize(string? country)
    {
        var code = country?.Trim().ToUpperInvariant();
        return code is not null && Numbers.ContainsKey(code) ? code : null;
    }

    public static int? NumberOf(string? country) => country is not null && Numbers.TryGetValue(country, out var number) ? number : null;
}

/// <summary>The codes of the Portuguese tax form (Anexo J) that the summary uses.</summary>
public static class TaxCodes
{
    public const string Shares = "G01";
    public const string Bonds = "G10";
    public const string Funds = "G20";
    public const string OtherSecurities = "G90";
    public const string DividendWithheldInPortugal = "E10";
    public const string Dividend = "E11";

    public static bool IsSale(string? code) => code is Shares or Bonds or Funds or OtherSecurities;

    public static bool IsDividend(string? code) => code is DividendWithheldInPortugal or Dividend;
}

/// <summary>
/// A listed security, shared by all accounts: public data only, never who holds it nor any text a person typed.
/// Tickers repeat between exchanges, so its identity is the ISIN.
/// </summary>
public sealed partial class Security
{
    public const int MaxTickerLength = 12;

    public string Isin { get; private set; } = string.Empty;
    public string Ticker { get; private set; } = string.Empty;
    public string? Country { get; private set; }

    /// <summary>Suggested code of the tax form.</summary>
    public string TaxCode { get; private set; } = TaxCodes.Shares;
    public DateTime CreatedAt { get; private set; }

    private Security()
    {
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9.-]*$")]
    private static partial Regex TickerFormat();

    /// <summary>Null when the file does not state a real ISIN, or its ticker is not one: such a security is not shared.</summary>
    public static Security? From(string? isin, string? ticker, string? name, DateTime utcNow)
    {
        var code = isin?.Trim().ToUpperInvariant();
        var symbol = ticker?.Trim().ToUpperInvariant();
        if (!SecurityFacts.IsIsin(code) || symbol is null || symbol.Length > MaxTickerLength || !TickerFormat().IsMatch(symbol))
        {
            return null;
        }

        return new Security
        {
            Isin = code!,
            Ticker = symbol,
            Country = SecurityFacts.CountryOf(code, symbol),
            TaxCode = SecurityFacts.TaxCodeOf(code, symbol, name, null),
            CreatedAt = utcNow,
        };
    }
}

/// <summary>What the ISIN, the ticker and the name of a security say about it. Suggestions: the person can change them.</summary>
public static partial class SecurityFacts
{
    /// <summary>Tickers of the Brazilian exchange: four letters and the number of the type of share.</summary>
    [GeneratedRegex("^[A-Z]{4}(3|4|5|6|11)$")]
    private static partial Regex BrazilianTicker();

    [GeneratedRegex(@"\b(ETF|ETFS|UCITS|FUND|FUNDS|FUNDO|FUNDOS|FII|FIAGRO|FDO)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FundName();

    /// <summary>Twelve characters whose last one checks the others.</summary>
    public static bool IsIsin(string? isin)
    {
        if (isin?.Length != 12 || !isin.All(char.IsAsciiLetterOrDigit) || !char.IsAsciiLetterUpper(isin[0]) || !char.IsAsciiLetterUpper(isin[1]) ||
            isin.Any(char.IsAsciiLetterLower))
        {
            return false;
        }

        var digits = string.Concat(isin.Select(c => char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10));
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[digits.Length - 1 - i] - '0';
            digit = i % 2 == 1 ? digit * 2 : digit;
            sum += digit > 9 ? digit - 9 : digit;
        }

        return sum % 10 == 0;
    }

    public static string? CountryOf(string? isin, string? ticker)
    {
        if (isin?.Length == 12)
        {
            // a BDR is issued in Brazil over a company of another country, which its ISIN does not tell
            return isin.StartsWith("BR", StringComparison.Ordinal) && isin.Substring(6, 3) == "BDR" ? null : TaxCountries.Normalize(isin[..2]);
        }

        return ticker is not null && BrazilianTicker().IsMatch(ticker) ? "BR" : null;
    }

    public static string TaxCodeOf(string? isin, string? ticker, string? name, string? classKey)
    {
        if (classKey == HoldingClasses.FixedIncome)
        {
            return TaxCodes.Bonds;
        }

        // CTF in a Brazilian ISIN is a share of a fund; without the ISIN, 11 is most often a fund
        var brazilianFund = isin?.Length == 12
            ? isin.StartsWith("BR", StringComparison.Ordinal) && isin.Substring(6, 3) == "CTF"
            : ticker is not null && ticker.EndsWith("11", StringComparison.Ordinal) && BrazilianTicker().IsMatch(ticker);
        return brazilianFund || classKey == HoldingClasses.RealEstateFunds || (name is not null && FundName().IsMatch(name))
            ? TaxCodes.Funds
            : TaxCodes.Shares;
    }
}

/// <summary>
/// A part of a sale and the purchase it came from. <paramref name="PurchaseDate"/> is null when no purchase covers it.
/// </summary>
public sealed record SaleLot(
    HoldingTrade Sale,
    decimal Quantity,
    decimal SaleValue,
    DateOnly? PurchaseDate,
    decimal? PurchaseValue,
    decimal Expenses)
{
    /// <summary>Shares received without paying.</summary>
    public bool Free => PurchaseValue == 0m;

    public decimal? Gain => PurchaseValue is { } cost ? SaleValue - cost - Expenses : null;
}

/// <summary>
/// The sales as the Portuguese tax counts them: the oldest shares of the same institution are sold first (CIRS, article 43).
/// The rest of Lemven uses the average cost, so the two results differ.
/// </summary>
public static class SaleLots
{
    private sealed class Lot(HoldingTrade buy)
    {
        public Guid HoldingId { get; } = buy.HoldingId;
        public DateOnly Date { get; } = buy.Date;
        public decimal Quantity { get; set; } = buy.Quantity;
        public decimal Cost { get; private set; } = decimal.Round(buy.Quantity * buy.Price, 2);
        public decimal Fees { get; private set; } = buy.Fees;

        /// <summary>The last piece takes what is left, so the pieces add up to the purchase.</summary>
        public (decimal Cost, decimal Fees) Take(decimal quantity)
        {
            var all = quantity >= Quantity;
            var cost = all ? Cost : decimal.Round(Cost * quantity / Quantity, 2);
            var fees = all ? Fees : decimal.Round(Fees * quantity / Quantity, 2);
            Quantity -= quantity;
            Cost -= cost;
            Fees -= fees;
            return (cost, fees);
        }
    }

    /// <summary><paramref name="trades"/>: all the trades of one security in one broker, also when it is in more than one holding.</summary>
    public static List<SaleLot> Of(IEnumerable<HoldingTrade> trades)
    {
        var result = new List<SaleLot>();
        var lots = new LinkedList<Lot>();
        var held = new Dictionary<Guid, decimal>();
        foreach (var trade in Holding.InOrder(trades))
        {
            var own = held.GetValueOrDefault(trade.HoldingId);
            switch (trade.Kind)
            {
                case HoldingTradeKind.Buy:
                    _ = lots.AddLast(new Lot(trade));
                    held[trade.HoldingId] = own + trade.Quantity;
                    break;

                case HoldingTradeKind.Split:
                    if (own > 0m)
                    {
                        foreach (var lot in lots.Where(l => l.HoldingId == trade.HoldingId))
                        {
                            lot.Quantity = lot.Quantity * trade.Quantity / own;
                        }

                        held[trade.HoldingId] = trade.Quantity;
                    }

                    break;

                default:
                    result.AddRange(Sell(trade, lots));
                    held[trade.HoldingId] = Math.Max(0m, own - trade.Quantity);
                    break;
            }
        }

        return result;
    }

    private static IEnumerable<SaleLot> Sell(HoldingTrade sale, LinkedList<Lot> lots)
    {
        var pending = sale.Quantity;
        var value = decimal.Round(sale.Quantity * sale.Price, 2);
        var fees = sale.Fees;
        while (pending > Holding.QuantityTolerance && lots.First is { } first)
        {
            var lot = first.Value;
            var quantity = Math.Min(pending, lot.Quantity);
            pending -= quantity;
            var last = pending <= Holding.QuantityTolerance;
            var piece = last ? value : decimal.Round(sale.Quantity * sale.Price * quantity / sale.Quantity, 2);
            var pieceFees = last ? fees : decimal.Round(sale.Fees * quantity / sale.Quantity, 2);
            value -= piece;
            fees -= pieceFees;
            var (cost, buyFees) = lot.Take(quantity);
            if (lot.Quantity <= Holding.QuantityTolerance)
            {
                lots.RemoveFirst();
            }

            yield return new SaleLot(sale, quantity, piece, lot.Date, cost, pieceFees + buyFees);
        }

        if (pending > Holding.QuantityTolerance)
        {
            yield return new SaleLot(sale, pending, value, null, null, fees);
        }
    }
}
