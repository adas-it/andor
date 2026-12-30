using System.Runtime.CompilerServices;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Ai;
using FluentAssertions;
using FluentAssertions.Execution;

namespace Andor.Accounts.ComponentTests;

/// <summary>A document of <c>Fixtures/Rules/</c>: what a reading without mistakes says, and the movement the rule makes of it.</summary>
/// <param name="Lines">The value in each category, empty when the movement has a single one. For a payslip, only the
/// categories that leave no doubt.</param>
/// <param name="SubCategory">The category of a movement without lines.</param>
/// <param name="Withheld">All the deductions of the payslip that are recorded.</param>
/// <param name="Withholdings">The part of them in each category, only the categories that leave no doubt.</param>
/// <param name="Ignored">Deductions the rule leaves out of the payslip.</param>
public sealed record DocumentRuleSample(string FileName, DocumentRule Rule, DocumentContent Content, DateOnly Date, decimal Value,
    IReadOnlyDictionary<string, decimal> Lines, string? SubCategory = null, decimal Withheld = 0,
    IReadOnlyDictionary<string, decimal>? Withholdings = null, decimal Ignored = 0)
{
    public string Path => DocumentRuleSamples.PathOf(FileName);

    /// <summary>Ten days before the payment, when the document arrives.</summary>
    public ExtractionContext Context => DocumentRuleSamples.ContextOn(Date.AddDays(-10));
}

/// <summary>Rules as an account has them (supplier, words and tax number as saved): Galp split in two, an internet package in up to three, Indaqua in one, no meal card debit.</summary>
public static class DocumentRuleSamples
{
    public const string Power = "Eletricidade", Gas = "Gás", Water = "Água", Tv = "TV por cabo", Internet = "Internet", Mobile = "Celular", Salary = "Salário", Meal = "Vale-alimentação";

    private const string Holiday = "Subsídio de férias", OtherIncome = "Outras receitas";
    private const string IncomeTax = "Imposto de renda", Social = "Segurança Social", Health = "Seguro de saúde", Absence = "Faltas e licenças";

    private static readonly IReadOnlyList<ContextSubCategory> SubCategories =
    [
        Sub(Power, "Casa"), Sub(Gas, "Casa"), Sub(Water, "Casa"), Sub("Saneamento", "Casa"), Sub("Resíduos", "Casa"),
        Sub(Tv, "Comunicação"), Sub(Internet, "Comunicação"), Sub(Mobile, "Comunicação"),
        Sub(IncomeTax, "Impostos"), Sub(Social, "Impostos"), Sub(Health, "Saúde"), Sub(Absence, "Trabalho"),
        Sub(Salary, "Trabalho", "income"), Sub(Meal, "Trabalho", "income"), Sub(Holiday, "Trabalho", "income"), Sub(OtherIncome, "Trabalho", "income"),
    ];

    private static readonly ContextPaymentMethod Debit = new(StableId.Of("Débito direto"), "Débito direto", 6, "automatic_debit", null, null, null);
    private static readonly ContextPaymentMethod Withheld = new(StableId.Of("Retido na fonte"), "Retido na fonte", 8, "withheld_at_source", null, null, null);

    /// <summary>The names have no category on purpose: only the rule can tell it.</summary>
    private static readonly IReadOnlyList<KnownMerchant> Merchants =
        [new("GALP", null, Debit.Id, 9), new("MEO", null, Debit.Id, 9), new("INDAQUA", null, Debit.Id, 9), new("EMPRESA EXEMPLO", null, Debit.Id, 9)];

    private static readonly DocumentRule SplitGalp = Rule(DocumentRuleKinds.SplitByService, "GALP",
        new DocumentRuleParams { Parts = [new("electricity", IdOf(Power)), new("natural_gas", IdOf(Gas))] });

    private static readonly DocumentRule SplitInternetPackage = Rule(DocumentRuleKinds.SplitByService, "MEO",
        new DocumentRuleParams { Parts = [new("tv", IdOf(Tv)), new("internet", IdOf(Internet)), new("mobile", IdOf(Mobile))] });

    private static readonly DocumentRule SingleIndaqua = Rule(DocumentRuleKinds.SingleLine, "INDAQUA", new DocumentRuleParams { SubCategoryId = IdOf(Water) },
        taxId: "510402887");

    /// <summary>For any employer, with the words printed: "vale alimentação" is not in "CARREG.CARTAO REF.".</summary>
    private static readonly DocumentRule NoMealCardDebit = Rule(DocumentRuleKinds.IgnoreItem, string.Empty,
        new DocumentRuleParams { Match = "CARREG.CARTAO REF." }, DocumentContents.Payslip);

    /// <summary>The categories the person gave to the lines of the payslip, by the words printed.</summary>
    public static readonly MovementChoices Choices = new()
    {
        Lines =
        [
            new("VENCIMENTO BASE", IdOf(Salary)), new("SUBSIDIO REF.LACARD", IdOf(Meal)), new("SUBSIDIO FERIAS", IdOf(Holiday)),
            new("REG. SEG.SOCIAL", IdOf(OtherIncome)), new("DE-VENCIMENTO BASE", IdOf(Absence)), new("IR-VENCIMENTO BASE", IdOf(Absence)),
            new("DESCONTO SEG.SOCIAL", IdOf(Social)), new("DESC.SEG.SOC.FERIAS", IdOf(Social)), new("I.R.S.", IdOf(IncomeTax)),
            new("I.R.S. SUBS. FERIAS", IdOf(IncomeTax)), new("SEGURO SAUDE", IdOf(Health)),
        ],
    };

    public static readonly IReadOnlyList<DocumentRuleSample> All =
    [
        // refunds of estimated gas: lines with a negative amount
        Galp("galp-2026-02.pdf", new(2026, 3, 11), 310.21m, 61.98m),
        Galp("galp-2026-03.pdf", new(2026, 4, 14), 92.14m, 10.16m),
        // the last pages are a plan to pay this bill in 6 instalments: the value is still the whole bill
        Galp("galp-2026-04.pdf", new(2026, 4, 28), 149.53m, 67.94m),
        // the package (tv, internet, phone and mobile) has a single price: all of it is internet
        InternetPackage("meo-2026-01.pdf", new(2026, 2, 5), 63.99m, 52.99m, 11.00m),
        // a sports channel, and digital contents charged in the usage of the mobile
        InternetPackage("meo-2026-06.pdf", new(2026, 7, 8), 102.83m, 54.21m, 19.46m, 29.16m),
        // most of the sports channel is given back
        InternetPackage("meo-2026-08.pdf", new(2026, 9, 7), 81.49m, 54.20m, 21.45m, 5.83m),
        InternetPackage("meo-2026-11.pdf", new(2026, 12, 10), 75.65m, 54.20m, 21.45m),
        // one payment for two invoices, of the water company and of the municipality
        Indaqua("indaqua-2026-02.pdf", new(2026, 2, 25), 84.12m, 31.84m),
        Indaqua("indaqua-2026-12.pdf", new(2026, 12, 28), 86.19m, 32.31m),
        Payslip("holerite-simples.pdf", new(2026, 7, 24), 1160.00m, new() { [Salary] = 1500, [Meal] = 120 },
            new() { [Social] = 165, [IncomeTax] = 135, [Health] = 40 }, 120,
            [new() { Label = "VENCIMENTO BASE", Amount = 1500 }, new() { Label = "SUBSIDIO REF.LACARD", Amount = 120 }],
            [
                new() { Label = "DESCONTO SEG.SOCIAL", Amount = 165 }, new() { Label = "I.R.S.", Amount = 135 },
                new() { Label = "CARREG.CARTAO REF.", Amount = 120 }, new() { Label = "SEGURO SAUDE", Amount = 40 },
            ]),
        // holiday pay, days taken back ("IR-VENCIMENTO BASE" is not income tax) and social security given back
        Payslip("holerite-ferias-e-acertos.pdf", new(2026, 6, 25), 1560.50m, new() { [Salary] = 1500, [Meal] = 48 },
            new() { [Social] = 324.50m, [IncomeTax] = 135, [Health] = 40 }, 48,
            [
                new() { Label = "VENCIMENTO BASE", Amount = 1500 }, new() { Label = "SUBSIDIO REF.LACARD", Amount = 48 },
                new() { Label = "SUBSIDIO FERIAS", Amount = 1500 }, new() { Label = "REG. SEG.SOCIAL", Amount = 110 },
            ],
            [
                new() { Label = "DE-VENCIMENTO BASE", Amount = 50 }, new() { Label = "IR-VENCIMENTO BASE", Amount = 1000 },
                new() { Label = "DESCONTO SEG.SOCIAL", Amount = 159.50m }, new() { Label = "DESC.SEG.SOC.FERIAS", Amount = 165 },
                new() { Label = "I.R.S. SUBS. FERIAS", Amount = 135 }, new() { Label = "CARREG.CARTAO REF.", Amount = 48 },
                new() { Label = "SEGURO SAUDE", Amount = 40 },
            ]),
    ];

    /// <summary>By file name, so that each document is a test of its own in the results.</summary>
    public static TheoryData<string> FileNames => [.. All.Select(x => x.FileName)];

    public static DocumentRuleSample Get(string fileName) => All.Single(x => x.FileName == fileName);

    public static string PathOf(string fileName, [CallerFilePath] string here = "")
        => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here)!, "Fixtures", "Rules", fileName);

    public static ExtractionContext ContextOn(DateOnly today) => new("EUR", today, SubCategories, [Debit, Withheld], Merchants);

    /// <summary>The movement to review is the one the rule should give, whoever read the document.</summary>
    public static void ShouldFollowTheRule(this DocumentRuleSample sample, MovementDraftBuilder.Result built, DocumentRules.Result ruled)
    {
        var draft = built.Draft;
        using var _ = new AssertionScope(sample.FileName);
        ruled.Rules.Select(r => r.Id).Should().Equal(sample.Rule.Id);
        ruled.IgnoredDeductions.Should().Be(sample.Ignored);
        built.WarningCodes.Should().NotContain([MovementDraftBuilder.Warnings.RuleSplitMissing, MovementDraftBuilder.Warnings.LinesDiscarded,
            MovementDraftBuilder.Warnings.PayslipTotalsMismatch, MovementDraftBuilder.Warnings.CurrencyMismatch]);
        draft.Kind.Should().Be(sample.Content.IsPayslip() ? "income" : "expense");
        draft.Value.Should().Be(sample.Value);
        (draft.Date is { } date ? DateOnly.FromDateTime(date) : (DateOnly?)null).Should().Be(sample.Date);
        (draft.Withholdings ?? []).Sum(w => w.Value).Should().Be(sample.Withheld);
        foreach (var (name, value) in sample.Withholdings ?? new Dictionary<string, decimal>())
        {
            (draft.Withholdings ?? []).Where(w => w.SubCategory?.Name == name).Sum(w => w.Value).Should().Be(value, $"it is what was withheld for {name}");
        }

        var lines = draft.Lines ?? [];
        if (sample.Lines.Count == 0)
        {
            lines.Should().BeEmpty();
            draft.SubCategory?.Name.Should().Be(sample.SubCategory);
            draft.SubCategory.Should().NotBeNull();
            return;
        }

        lines.Sum(l => l.Value).Should().Be(sample.Value);
        foreach (var (name, value) in sample.Lines)
        {
            // the cents of rounding may be in one part or in the other; a payslip has none
            var tolerance = sample.Content.IsPayslip() ? 0 : DocumentContents.Rounding;
            lines.Where(l => l.SubCategory?.Name == name).Sum(l => l.Value).Should().BeApproximately(value, tolerance, $"it is the part of {name}");
        }
    }

    private static ContextSubCategory Sub(string name, string category, string type = "expense")
        => new(StableId.Of(name), name, StableId.Of(category), category, type, null, null);

    private static Guid IdOf(string name) => SubCategories.Single(s => s.Name == name).Id;

    private static DocumentRule Rule(string kind, string supplier, DocumentRuleParams parameters, string type = "", string taxId = "")
        => DocumentRule.New(Guid.NewGuid(), Guid.NewGuid(),
            new DocumentRuleData(kind, supplier, taxId, type, string.Empty, parameters.ToJson()), DateTime.UtcNow);

    private static DocumentContent Bill(string issuer, DateOnly due, params DocumentPart[] parts) => new()
    {
        DocumentType = "invoice", Issuer = new DocumentIssuer { Name = issuer }, Currency = "EUR", DueDate = due.ToString("yyyy-MM-dd"),
        Total = parts.Sum(p => p.Amount), Parts = parts,
    };

    private static DocumentRuleSample Galp(string file, DateOnly due, decimal power, decimal gas)
        => new(file, SplitGalp, Bill("Galp", due,
                new DocumentPart { Label = "Eletricidade", Service = "electricity", Amount = power },
                new DocumentPart { Label = "Gás natural", Service = "natural_gas", Amount = gas }),
            due, power + gas, new Dictionary<string, decimal> { [Power] = power, [Gas] = gas });

    /// <summary>The bill has 3 decimals: its parts in cents may miss one from the total.</summary>
    private static DocumentRuleSample InternetPackage(string file, DateOnly due, decimal total, decimal package, decimal mobile, decimal tv = 0)
    {
        List<DocumentPart> parts =
            [new() { Label = "Internet (pacote)", Service = "internet", Amount = package }, new() { Label = "Telemóvel", Service = "mobile", Amount = mobile }];
        var lines = new Dictionary<string, decimal> { [Internet] = package, [Mobile] = mobile, [Tv] = tv };
        if (tv > 0)
        {
            parts.Add(new() { Label = "Televisão", Service = "tv", Amount = tv });
        }

        return new(file, SplitInternetPackage, Bill("MEO", due, [.. parts]) with { Total = total }, due, total, lines);
    }

    private static DocumentRuleSample Indaqua(string file, DateOnly due, decimal company, decimal municipality)
        => new(file, SingleIndaqua, Bill("Indaqua", due,
                new DocumentPart { Label = "Água", Service = "water", Amount = company },
                new DocumentPart { Label = "Saneamento e resíduos", Service = "sewage", Amount = municipality }),
            due, company + municipality, new Dictionary<string, decimal>(), Water);

    private static DocumentRuleSample Payslip(string file, DateOnly paid, decimal net, Dictionary<string, decimal> lines,
        Dictionary<string, decimal> withholdings, decimal ignored,
        DocumentItem[] earnings, DocumentItem[] deductions)
    {
        var gross = earnings.Sum(e => e.Amount);
        var content = new DocumentContent
        {
            DocumentType = DocumentContents.Payslip, Issuer = new DocumentIssuer { Name = "EMPRESA EXEMPLO, S.A." }, Currency = "EUR",
            PaidDate = paid.ToString("yyyy-MM-dd"), Total = gross,
            Payslip = new DocumentPayslip { Earnings = earnings, Deductions = deductions, Net = net },
        };
        return new(file, NoMealCardDebit, content, paid, gross, lines, Withheld: deductions.Sum(d => d.Amount) - ignored, Withholdings: withholdings,
            Ignored: ignored);
    }
}
