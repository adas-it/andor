using System.Runtime.CompilerServices;
using Andor.Accounts.Application.Ai;

namespace Andor.Accounts.ComponentTests;

/// <summary>What a person reads in a photo of <c>Fixtures/Receipts/</c>.</summary>
/// <param name="Names">Any of these is a right name for the store: the brand or the company that issued the receipt.</param>
/// <param name="Last4">The end of the card, null when the receipt does not print it.</param>
/// <param name="StoreBalance">What was paid with the balance of the loyalty card.</param>
/// <param name="TaxId">Tax number of the store, null when the print is too faded to tell.</param>
/// <param name="SubCategory">Null when more than one would be right.</param>
/// <param name="OnlySaysVisa">It names the brand without the end of the card.</param>
public sealed record ReceiptSample(string FileName, string[] Names, DateOnly Date, decimal Amount, string? Last4 = null,
    decimal? StoreBalance = null, string? TaxId = null, string? SubCategory = null, bool OnlySaysVisa = false)
{
    public string Path => ReceiptSamples.PathOf(FileName);
}

/// <summary>The photos with the personal data painted over, and the right answers. All of them are in euros.</summary>
public static class ReceiptSamples
{
    public const string CreditLast4 = "3298", DebitLast4 = "5073", OtherDebitLast4 = "8043";

    public const string Groceries = "Supermercado", Restaurant = "Restaurante", Fuel = "Combustível", PetFood = "Ração";

    private static readonly string[] Brico = ["Bricomarché", "Bricoliveira"];

    public static readonly IReadOnlyList<ReceiptSample> All =
    [
        new("2026-12-19-brasa-rio.jpg", ["Brasa Rio"], new(2026, 12, 19), 28.60m, SubCategory: Restaurant),
        new("2026-12-19-mcdonalds.jpg", ["McDonald's", "Cool Food"], new(2026, 12, 19), 4.70m, CreditLast4, TaxId: "518606376", SubCategory: Restaurant),
        new("2026-12-20-bricomarche.jpg", Brico, new(2026, 12, 20), 46.66m, TaxId: "516341790", OnlySaysVisa: true),
        new("2026-12-20-bricomarche-2.jpg", Brico, new(2026, 12, 20), 39.99m, TaxId: "516341790", SubCategory: PetFood),
        new("2026-12-20-mercadona.jpg", ["Mercadona"], new(2026, 12, 20), 13.30m, CreditLast4, TaxId: "514038942", SubCategory: Groceries),
        new("2026-12-21-bricomarche.jpg", Brico, new(2026, 12, 21), 17.98m, TaxId: "516341790", OnlySaysVisa: true),
        new("2026-12-22-aldi.jpg", ["Aldi"], new(2026, 12, 22), 9.99m, OtherDebitLast4, TaxId: "516245708"),
        new("2026-12-22-galp.jpg", ["Galp", "Irmãos Peres"], new(2026, 12, 22), 81.23m, DebitLast4, StoreBalance: 16.58m, TaxId: "501150633", SubCategory: Fuel),
        new("2026-12-23-mercadona.jpg", ["Mercadona"], new(2026, 12, 23), 17.65m, DebitLast4, TaxId: "514038942"),
        new("2026-12-24-bricomarche.jpg", Brico, new(2026, 12, 24), 29.35m, TaxId: "516341790"),
        new("2026-12-27-bricomarche.jpg", Brico, new(2026, 12, 27), 15.77m, TaxId: "516341790", OnlySaysVisa: true),
        new("2026-12-27-intermarche.jpg", ["Intermarché", "Interoliveira"], new(2026, 12, 27), 7.21m, CreditLast4, TaxId: "515019933", SubCategory: Groceries),
        new("2026-12-27-pingo-doce.jpg", ["Pingo Doce"], new(2026, 12, 27), 19.53m, CreditLast4, TaxId: "500829993", SubCategory: Groceries),
        new("2026-12-30-pingo-doce.jpg", ["Pingo Doce"], new(2026, 12, 30), 6.00m, CreditLast4, TaxId: "500829993", SubCategory: Groceries),
    ];

    /// <summary>By file name, so that each photo is a test of its own in the results.</summary>
    public static TheoryData<string> FileNames => [.. All.Select(x => x.FileName)];

    public static ReceiptSample Get(string fileName) => All.Single(x => x.FileName == fileName);

    public static string PathOf(string fileName, [CallerFilePath] string here = "")
        => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here)!, "Fixtures", "Receipts", fileName);

    /// <summary>The proposal of a reading without mistakes, with the ids of the account that asked for it.</summary>
    public static ProposedMovement RightReading(ReceiptSample sample, ExtractionContext context) => new()
    {
        DocumentType = "receipt", Type = "expense", Name = sample.Names[0], IssuerTaxId = sample.TaxId ?? "", Amount = sample.Amount,
        // as printed, never the currency of the account: that would hide a wrong "other currency" notice
        Currency = "EUR",
        IssueDate = sample.Date.ToString("yyyy-MM-dd"),
        PaymentMethodId = sample.Last4 is null ? null : context.PaymentMethods.SingleOrDefault(m => m.Last4 == sample.Last4)?.Id.ToString(),
        SubCategoryId = context.SubCategories.FirstOrDefault(s => s.Name == sample.SubCategory)?.Id.ToString(),
        Discount = sample.StoreBalance is { } balance ? new ProposedDiscount { Amount = balance, Kind = "store_balance" } : null,
        Confidence = new ProposedConfidence { Amount = 0.98, Name = 0.95, Date = 0.95, Category = 0.9, PaymentMethod = 0.9 },
    };
}
