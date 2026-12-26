using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Ai;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.ComponentTests;

/// <summary>The rules of an account over documents already read, with made-up documents: no model and no database.</summary>
public sealed class DocumentRulesTests
{
    private static readonly Guid Water = Guid.NewGuid(), Sewage = Guid.NewGuid(), Power = Guid.NewGuid(), Gas = Guid.NewGuid();
    private static readonly Guid Salary = Guid.NewGuid(), Meal = Guid.NewGuid(), Tax = Guid.NewGuid(), Social = Guid.NewGuid();
    private static readonly Guid Debit = Guid.NewGuid(), Withheld = Guid.NewGuid(), Card = Guid.NewGuid();

    private static ContextSubCategory Sub(Guid id, string name, string type = "expense") => new(id, name, Guid.NewGuid(), "Casa", type, null, null);

    private static readonly ExtractionContext Context = new("EUR", new DateOnly(2026, 3, 20),
        [Sub(Water, "Água"), Sub(Sewage, "Saneamento"), Sub(Power, "Luz"), Sub(Gas, "Gás"), Sub(Salary, "Salário", "income"),
            Sub(Meal, "Subsídio", "income"), Sub(Tax, "IRS"), Sub(Social, "Segurança Social")],
        [new ContextPaymentMethod(Debit, "Débito direto", 6, "automatic_debit", null, null, null),
            new ContextPaymentMethod(Withheld, "Retido na fonte", 8, "withheld_at_source", null, null, null),
            new ContextPaymentMethod(Card, "Visa", 3, "credit", 10, 20, null, "4321")],
        [new KnownMerchant("AGUAS DO RIO", Water, Debit, 9), new KnownMerchant("ENERGIAS UNIDAS", null, Debit, 9),
            new KnownMerchant("FABRICA", Salary, Debit, 4), new KnownMerchant("IRS", Tax, Withheld, 4),
            new KnownMerchant("Segurança Social", Social, Withheld, 4), new KnownMerchant("Subsídio de refeição", Meal, Debit, 4)]);

    private static DocumentRule Rule(string kind, string supplier = "", DocumentRuleParams? parameters = null, string type = "", string taxId = "")
        => DocumentRule.New(Guid.NewGuid(), Guid.NewGuid(),
            new DocumentRuleData(kind, supplier, taxId, type, string.Empty, (parameters ?? new DocumentRuleParams()).ToJson()), DateTime.UtcNow);

    /// <summary>One payment for two invoices, with the services of the water company.</summary>
    private static readonly DocumentContent WaterBill = new()
    {
        DocumentType = "invoice",
        Issuer = new DocumentIssuer { Name = "Águas do Rio, S.A.", TaxId = "PT 500 000 001" },
        Numbers = ["FT A/1", "FT A/2"],
        Currency = "EUR",
        IssueDate = "2026-03-01",
        DueDate = "2026-03-28",
        Total = 50.00m,
        Parts =
        [
            new DocumentPart { Label = "Água", Service = "water", Net = 28, Taxes = 2, Amount = 30 },
            new DocumentPart { Label = "Saneamento", Service = "sewage", Net = 18, Taxes = 2, Amount = 20 },
        ],
    };

    /// <summary>Services printed before taxes; whole costs in cents that miss one from the total.</summary>
    private static readonly DocumentContent EnergyBill = new()
    {
        DocumentType = "invoice",
        Issuer = new DocumentIssuer { Name = "Energias Unidas", TaxId = "500000002" },
        Currency = "EUR",
        IssueDate = "2026-03-02",
        DueDate = "2026-03-22",
        Total = 100.00m,
        Parts =
        [
            new DocumentPart { Label = "Eletricidade", Service = "electricity", Net = 60, Taxes = 14.33m, Amount = 74.33m },
            new DocumentPart { Label = "Gás natural", Service = "natural_gas", Net = 20, Taxes = 5.66m, Amount = 25.66m },
        ],
    };

    private static readonly DocumentContent Payslip = new()
    {
        DocumentType = "payslip",
        Issuer = new DocumentIssuer { Name = "Fábrica" },
        Currency = "EUR",
        PaidDate = "2026-03-19",
        Total = 1200,
        Payslip = new DocumentPayslip
        {
            Earnings = [new() { Label = "Vencimento", Amount = 1010 }, new() { Label = "Acerto vencimento", Amount = -10 }, new() { Label = "Subsídio de refeição", Amount = 200 }],
            Deductions = [new() { Label = "IRS", Amount = 100 }, new() { Label = "Segurança Social", Amount = 110 }, new() { Label = "Desc. vale refeição", Amount = 200 }],
            Net = 790,
        },
    };

    private static MovementProposals.Result Build(DocumentContent content, MovementChoices? choices = null, params DocumentRule[] rules)
    {
        var problems = DocumentContents.Problems(content);
        return MovementProposals.Build(DocumentContents.Settle(content, problems), choices ?? new MovementChoices(), rules, Context);
    }

    [Fact]
    public void TwoInvoicesWithOnePayment_AreOneMovement_WithoutASplit()
    {
        var rule = Rule(DocumentRuleKinds.SingleLine, "Aguas do Rio");

        var result = Build(WaterBill, null, rule);

        result.Missing.Should().BeEmpty();
        var draft = result.Built.Draft;
        draft.Value.Should().Be(50);
        draft.Lines.Should().BeNull();
        draft.SubCategory!.Name.Should().Be("Água", "it is the category used before with this supplier");
        draft.PaymentMethod!.Name.Should().Be("Débito direto");
        draft.Status.Should().Be("planned");
        draft.Description.Should().Contain("FT A/1").And.Contain("FT A/2");
        result.Ruled.Rules.Should().ContainSingle().Which.Id.Should().Be(rule.Id);
        MovementProposals.Rows(draft).Should().ContainSingle();
    }

    [Theory]
    [InlineData("energia", "gas")]
    [InlineData("Eletricidade", "Gás natural")]
    [InlineData("electricity", "natural_gas")]
    public void AnEnergyBill_IsSplitByService_WithTheTaxesOfEach_AddingUpToTheTotal(string power, string gas)
    {
        var rule = Rule(DocumentRuleKinds.SplitByService, "ENERGIAS UNIDAS",
            new DocumentRuleParams { Parts = [new(power, Power), new(gas, Gas)] });

        var draft = Build(EnergyBill, null, rule).Built.Draft;

        // the cent of rounding goes to the largest part
        draft.Lines!.Select(l => (l.SubCategory!.Name, l.Value)).Should().Equal(("Luz", 74.34m), ("Gás", 25.66m));
        draft.Lines!.Sum(l => l.Value).Should().Be(draft.Value);
    }

    [Fact]
    public void PartsThatDoNotAddUp_NeverMakeASplit()
    {
        var wrong = EnergyBill with { Parts = [EnergyBill.Parts[0] with { Amount = 60 }, EnergyBill.Parts[1]] };
        var rule = Rule(DocumentRuleKinds.SplitByService, "Energias Unidas", new DocumentRuleParams { Parts = [new("energia", Power), new("gas", Gas)] });

        var result = Build(wrong, null, rule);

        DocumentContents.Problems(wrong).Should().Equal(DocumentContents.PartsMismatch);
        result.Built.Draft.Lines.Should().BeNull();
        result.Ruled.Rules.Should().BeEmpty();
        result.Built.WarningCodes.Should().Contain(MovementDraftBuilder.Warnings.RuleSplitMissing);
        result.Missing.Should().Equal("subcategory");
    }

    [Fact]
    public void ThePayslip_KeepsTheAllowance_LeavesOutItsDeduction_AndStillMatchesTheNet()
    {
        var rule = Rule(DocumentRuleKinds.IgnoreItem, type: "payslip", parameters: new DocumentRuleParams { Match = "vale refeição" });

        var with = Build(Payslip, new MovementChoices { Lines = [new("Vencimento", Salary), new("Acerto vencimento", Tax)] }, rule);
        var without = Build(Payslip);

        DocumentContents.Problems(Payslip).Should().BeEmpty("a negative line is a correction, not an error");
        with.Missing.Should().BeEmpty();
        with.Built.WarningCodes.Should().BeEmpty();
        var draft = with.Built.Draft;
        draft.Value.Should().Be(1210);
        (draft.NetValue, draft.IgnoredDeductions).Should().Be((790m, 200m));
        draft.Lines!.Select(l => (l.Label, l.Value)).Should().Equal(("Vencimento", 1010m), ("Subsídio de refeição", 200m));
        draft.Withholdings!.Select(w => (w.Label, w.Value)).Should()
            .BeEquivalentTo([("IRS", 100m), ("Segurança Social", 110m), ("Acerto vencimento", 10m)]);
        without.Built.Draft.Withholdings.Should().HaveCount(4);
        without.Missing.Should().Equal("subcategory");
    }

    [Fact]
    public void AnItemOnBothSides_TakesTheChoiceOfItsOwnType()
    {
        var both = Payslip with
        {
            Payslip = new DocumentPayslip { Earnings = [new() { Label = "Prémio", Amount = 100 }, new() { Label = "Vencimento", Amount = 900 }], Deductions = [new() { Label = "Prémio", Amount = 100 }], Net = 900 },
        };

        var draft = Build(both, new MovementChoices { Lines = [new("Prémio", Meal), new("Prémio", Tax), new("Vencimento", Salary)] }).Built.Draft;

        draft.Lines!.Select(l => l.SubCategory!.Name).Should().Equal("Subsídio", "Salário");
        draft.Withholdings![0].SubCategory!.Name.Should().Be("IRS");
    }

    [Fact]
    public void ThePayslipRows_AreTheGrossAndEachDeduction()
    {
        var rule = Rule(DocumentRuleKinds.IgnoreItem, type: "payslip", parameters: new DocumentRuleParams { Match = "vale refeição" });
        var choices = new MovementChoices { Lines = [new("Vencimento", Salary), new("Acerto vencimento", Tax)] };

        var rows = MovementProposals.Rows(Build(Payslip, choices, rule).Built.Draft);

        rows.Select(r => (r.Name, r.Value)).Should().Equal(("Fábrica", 1210m), ("IRS", 100m), ("Segurança Social", 110m), ("Acerto vencimento", 10m));
        rows.Skip(1).Should().OnlyContain(r => r.PaymentMethodId.Value == Withheld);
        rows[0].Lines!.Sum(l => l.Value).Should().Be(1210);
    }

    [Fact]
    public void ARuleIgnoredThisTime_OrOfAnotherSupplier_OrWithACategoryThatIsGone_DoesNothing()
    {
        var split = new DocumentRuleParams { Parts = [new("energia", Power), new("gas", Gas)] };
        var rule = Rule(DocumentRuleKinds.SplitByService, "Energias Unidas", split);

        Build(EnergyBill, new MovementChoices { SubCategoryId = Power, IgnoreRuleIds = [rule.Id] }, rule).Ruled.Rules.Should().BeEmpty();
        Build(EnergyBill, null, Rule(DocumentRuleKinds.SplitByService, "Outra", split)).Ruled.Rules.Should().BeEmpty();
        Build(EnergyBill, null, Rule(DocumentRuleKinds.Defaults, "Energias Unidas", new DocumentRuleParams { SubCategoryId = Guid.NewGuid() }))
            .Ruled.Rules.Should().BeEmpty();
        Build(Payslip, null, Rule(DocumentRuleKinds.Defaults, "Fábrica", new DocumentRuleParams { Name = "X" })).Ruled.Rules.Should().BeEmpty("it is for bills");
    }

    [Fact]
    public void TheDefaults_AndTheTaxNumber_RecognizeASupplierThatChangedItsName()
    {
        var rule = Rule(DocumentRuleKinds.Defaults, "Nome antigo", new DocumentRuleParams { Name = "Água de casa", SubCategoryId = Sewage, PaymentMethodId = Card },
            taxId: "500000001");

        var draft = Build(WaterBill, new MovementChoices { Date = new DateOnly(2026, 3, 5) }, rule).Built.Draft;

        draft.Name.Should().Be("Água de casa");
        draft.SubCategory!.Name.Should().Be("Saneamento");
        draft.PaymentMethod!.Name.Should().Be("Visa");
        draft.Invoice.Should().NotBeNull();
        draft.Status.Should().Be("realized");
    }

    [Fact]
    public void WhatIsMissing_IsSaid_AndAForeignCurrencyIsNotConverted()
    {
        var unknown = WaterBill with { Issuer = new DocumentIssuer { Name = "Nova Loja" }, Parts = [] };

        Build(unknown).Missing.Should().Equal("subcategory", "payment_method");
        Build(unknown with { Payment = new DocumentPayment { Last4 = "4321" } }, new MovementChoices { SubCategoryId = Water }).Missing.Should().BeEmpty();
        Build(WaterBill with { Currency = "USD" }).Missing.Should().Equal("currency");
        Build(Payslip with { Payslip = Payslip.Payslip with { Deductions = [new() { Label = "Sindicato", Amount = 1210 }], Net = -10 } })
            .LinesWithoutSubCategory.Should().Contain("Sindicato");
    }

    [Theory]
    [InlineData("€")]
    [InlineData(" eur ")]
    [InlineData("Euros")]
    public void ACurrencyWrittenAsPrinted_IsNotAnotherCurrency(string printed)
    {
        // as read now and as kept by an earlier reading
        Build(DocumentContents.Clean(WaterBill with { Currency = printed })).Missing.Should().NotContain("currency");
        Build(WaterBill with { Currency = printed }).Missing.Should().NotContain("currency");
        DocumentContents.Clean(WaterBill with { Currency = printed }).Currency.Should().Be("EUR");
    }

    [Fact]
    public void WhatAModelSends_IsBounded()
    {
        var clean = DocumentContents.Clean(new DocumentContent
        {
            DocumentType = "<script>", Total = 10.005m, Issuer = null!, Parts = null!, Payslip = null!, Payment = null!,
            Facts = [.. Enumerable.Range(0, 100).Select(i => new DocumentFact { Label = $"{i}", Value = new string('x', 5000) })],
        });

        clean.DocumentType.Should().Be("other");
        clean.Total.Should().Be(10.01m);
        clean.Facts.Should().HaveCount(DocumentContents.MaxFacts).And.OnlyContain(f => f.Value.Length <= 300);
        clean.Issuer.Name.Should().BeEmpty();
    }

    [Fact]
    public void Credits_AreTheCostOfEveryToken_RoundedUp()
    {
        var prices = new Dictionary<string, AiModelPrice>
        {
            ["small"] = new() { Input = 0.10m, CacheWrite = 0.125m, CacheRead = 0.01m, Output = 0.50m },
            ["large"] = new() { Input = 4, CacheWrite = 5, CacheRead = 0.20m, Output = 20 },
        };

        // 1000*0.10 + 20*0.50 = 110; 5000*4 + 2000*5 + 100000*0.20 + 1000*20 = 70000; US$ 0.07011 = 70.11 credits
        AiCredits.Of([new AiCall("small", new AiTokens(1_000, 20)), new AiCall("large", new AiTokens(5_000, 1_000, 2_000, 100_000))], prices).Should().Be(71);
        AiCredits.Of([new AiCall("small", new AiTokens(1, 1))], prices).Should().Be(1);
    }

    [Fact]
    public void AModelWithoutAPrice_StopsTheService()
    {
        var validator = new AiPricesValidator(Options.Create(new AssistantOptions { Model = "new-model" }));
        var price = new AiModelPrice { Input = 1, CacheRead = 1, CacheWrite = 1, Output = 1 };
        var options = new AiOptions { Prices = new Dictionary<string, AiModelPrice> { ["claude-haiku-5-5"] = price } };

        validator.Validate(null, options).FailureMessage.Should().Contain("new-model").And.NotContain("haiku");
        options.Prices["new-model"] = price;
        validator.Validate(null, options).Succeeded.Should().BeTrue();
    }
}
