using System.Text.Json;
using Andor.Accounts.Contracts.Assistant;

namespace Andor.Accounts.Application.Ai.Documents;

/// <summary>
/// Checks and tidies what a model (Larito's or the person's own) read from a document: known values, bounded texts and
/// lists, and sums made by the code.
/// </summary>
public static class DocumentContents
{
    public const string PartsMismatch = "parts_mismatch";
    public const string PayslipMismatch = "payslip_mismatch";
    public const string Payslip = "payslip";
    public const string Statement = "statement";
    public const int MaxFacts = 40;

    /// <summary>What rounding each line to cents may add up to. More than this is a wrong reading.</summary>
    public const decimal Rounding = 0.05m;

    private const int MaxLabel = 120;
    private const int MaxValue = 300;
    private const int MaxItems = 40;
    private const int MaxParts = 20;
    private const int MaxNumbers = 10;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static readonly IReadOnlyList<string> Types = ["invoice", "receipt", "payment_proof", Payslip, Statement, "other"];

    public static string Write(DocumentContent content) => JsonSerializer.Serialize(content, Json);

    public static DocumentContent Read(string json) => JsonSerializer.Deserialize<DocumentContent>(json, Json) ?? new DocumentContent();

    public static bool IsPayslip(this DocumentContent content) => content.DocumentType == Payslip;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static string Cut(string? text, int max)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length <= max)
        {
            return trimmed;
        }

        return trimmed[..(char.IsHighSurrogate(trimmed[max - 1]) ? max - 1 : max)];
    }

    private static List<DocumentItem> Items(IReadOnlyList<DocumentItem>? items)
        => [.. (items ?? []).Where(i => i is { Amount: not 0 }).Take(MaxItems).Select(i => new DocumentItem { Label = Cut(i.Label, MaxLabel), Amount = Cents(i.Amount) })];

    /// <summary>The ISO code of a currency written as printed ("€", "R$"): a symbol is not another currency.</summary>
    public static string CurrencyCode(string? currency)
        => (currency ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "€" or "EURO" or "EUROS" => "EUR",
            "R$" or "REAL" or "REAIS" => "BRL",
            "£" => "GBP",
            "$" or "US$" => "USD",
            var code => code,
        };

    /// <summary>Known values, cents and bounded sizes; a missing part of the JSON is an empty one.</summary>
    public static DocumentContent Clean(DocumentContent content)
    {
        var type = content.DocumentType?.Trim().ToLowerInvariant();
        var payslip = type == Payslip
            ? new DocumentPayslip
            {
                Earnings = Items(content.Payslip?.Earnings),
                Deductions = Items(content.Payslip?.Deductions),
                Net = Cents(content.Payslip?.Net ?? 0),
            }
            : new DocumentPayslip();
        return new DocumentContent
        {
            DocumentType = type is not null && Types.Contains(type) ? type : "other",
            Issuer = new DocumentIssuer { Name = Cut(content.Issuer?.Name, MaxLabel), TaxId = Cut(content.Issuer?.TaxId, 30) },
            Numbers = [.. (content.Numbers ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Take(MaxNumbers).Select(n => Cut(n, 60))],
            Currency = Cut(CurrencyCode(content.Currency), 3),
            IssueDate = Cut(content.IssueDate, 10),
            DueDate = Cut(content.DueDate, 10),
            PaidDate = Cut(content.PaidDate, 10),
            Period = Cut(content.Period, 40),
            Total = Cents(content.Total),
            Payment = new DocumentPayment { Method = Cut(content.Payment?.Method, 60), Last4 = Cut(content.Payment?.Last4, 4) },
            Parts = type == Payslip
                ? []
                : [.. (content.Parts ?? []).Where(p => p is { Amount: not 0 }).Take(MaxParts).Select(p => new DocumentPart
                {
                    Label = Cut(p.Label, MaxLabel),
                    Service = DocumentServices.Known(p.Service),
                    Net = Cents(p.Net),
                    Taxes = Cents(p.Taxes),
                    Amount = Cents(p.Amount),
                })],
            Payslip = payslip,
            Facts = [.. (content.Facts ?? []).Where(f => !string.IsNullOrWhiteSpace(f?.Value)).Take(MaxFacts)
                .Select(f => new DocumentFact { Label = Cut(f.Label, MaxLabel), Value = Cut(f.Value, MaxValue) })],
        };
    }

    /// <summary>What does not add up: the parts against the total, the lines of a payslip against its net.</summary>
    public static IReadOnlyList<string> Problems(DocumentContent content)
    {
        var problems = new List<string>();
        if (content.Parts.Count > 0 && Math.Abs(content.Parts.Sum(p => p.Amount) - content.Total) > Rounding)
        {
            problems.Add(PartsMismatch);
        }

        if (content.IsPayslip() && content.Payslip.Earnings.Sum(e => e.Amount) - content.Payslip.Deductions.Sum(d => d.Amount) != content.Payslip.Net)
        {
            problems.Add(PayslipMismatch);
        }

        return problems;
    }

    /// <summary>
    /// What is kept: parts that do not add up are left out (no split is ever proposed from them) and the cents of rounding
    /// go to the largest part, so the parts are exactly the total.
    /// </summary>
    public static DocumentContent Settle(DocumentContent content, IReadOnlyList<string> problems)
    {
        if (content.Parts.Count == 0)
        {
            return content;
        }

        if (problems.Contains(PartsMismatch))
        {
            return content with { Parts = [] };
        }

        var difference = content.Total - content.Parts.Sum(p => p.Amount);
        var largest = content.Parts.MaxBy(p => p.Amount);
        return difference == 0
            ? content
            : content with { Parts = [.. content.Parts.Select(p => ReferenceEquals(p, largest) ? p with { Amount = p.Amount + difference } : p)] };
    }

    /// <summary>Nothing worth keeping: no total and nobody who issued it.</summary>
    public static bool IsUnreadable(DocumentContent content)
        => content.Total <= 0 && content.Payslip.Earnings.Count == 0 && content.Issuer.Name.Length == 0;
}

/// <summary>The services a bill may charge, and the words people and bills use for them (pt, es, en).</summary>
public static class DocumentServices
{
    public const string Other = "other";

    // gas before electricity: "energia do gás natural" is gas
    private static readonly IReadOnlyList<(string Service, string[] Words)> Services =
    [
        ("natural_gas", ["GAS"]),
        ("electricity", ["ELETRICIDADE", "ELECTRICIDADE", "ELECTRICIDAD", "ELECTRICITY", "ENERGIA", "ENERGY", "LUZ", "POWER"]),
        ("sewage", ["SANEAMENTO", "SANEAMIENTO", "ESGOTO", "ALCANTARILLADO", "SEWAGE"]),
        ("waste", ["RESIDUOS", "LIXO", "BASURA", "WASTE"]),
        ("water", ["AGUA", "WATER"]),
        ("internet", ["INTERNET", "FIBRA", "FIBER", "BROADBAND"]),
        ("tv", ["TV", "TELEVISAO", "TELEVISION"]),
        ("mobile", ["MOVEL", "TELEMOVEL", "CELULAR", "MOVIL", "MOBILE"]),
        ("phone", ["TELEFONE", "TELEFONO", "PHONE", "VOZ"]),
        ("insurance", ["SEGURO", "INSURANCE"]),
    ];

    public static IReadOnlyList<string> All { get; } = [.. Services.Select(s => s.Service), Other];

    public static string Known(string? service)
        => service?.Trim().ToLowerInvariant() is { } value && All.Contains(value) ? value : Other;

    /// <summary>The service a text names ("Energia", "natural_gas"), or null.</summary>
    public static string? Of(string? text)
    {
        var words = DocumentNames.Words(text);
        var known = Known(text);
        return known != Other ? known : Services.Where(s => s.Words.Any(words.Contains)).Select(s => s.Service).FirstOrDefault();
    }
}
