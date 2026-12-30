using System.Text.Json;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Infrastructure.Ai;
using FluentAssertions;

namespace Andor.Accounts.ComponentTests;

/// <summary>What Larito asks about a purchase with items out of place, and the rules that answer for the person: no model, no database.</summary>
public sealed class OddItemsTests
{
    private static ContextSubCategory Sub(string name, Guid? id = null, string type = "expense")
        => new(id ?? Guid.NewGuid(), name, Guid.NewGuid(), "Casa", type, null, null);

    private static readonly ContextSubCategory Groceries = Sub("Supermercado"), Beauty = Sub("Perfumes"), Toys = Sub("Brinquedos"),
        Pets = Sub("Pets"), Gifts = Sub("Lembranças", OddItems.Gifts), Salary = Sub("Salário", type: "income");
    private static readonly ContextPaymentMethod Debit = new(Guid.NewGuid(), "Débito", 2, "debit", null, null, null);

    private static ExtractionContext Context(params ContextSubCategory[] subs) => new("EUR", new DateOnly(2026, 12, 30), subs, [Debit], []);

    private static readonly ExtractionContext All = Context(Groceries, Beauty, Toys, Pets, Gifts, Salary);

    private static ProposedOddItem Item(string label, string group, decimal amount, ContextSubCategory? sub = null)
        => new() { Label = label, Group = group, Amount = amount, SubCategoryId = sub?.Id.ToString() ?? "" };

    private static ProposedMovement Purchase(params ProposedOddItem[] items) => new()
    {
        DocumentType = "receipt", Type = "expense", Name = "SUPER BOM", Amount = 50m, Currency = "EUR", IssueDate = "2026-12-23",
        PaymentMethodId = Debit.Id.ToString(), SubCategoryId = Groceries.Id.ToString(), OddItems = [.. items],
        Confidence = new ProposedConfidence { Amount = 1, Name = 1, Date = 1, Category = 0.9, PaymentMethod = 1 },
    };

    private static readonly ProposedMovement Perfume = Purchase(
        Item("BATOM", ItemGroups.Cosmetics, 7.90m, Beauty), Item("PERFUME FLOR", ItemGroups.Cosmetics, 20m, Beauty));

    private static DocumentRule Rule(string kind, string? match = null, ContextSubCategory? sub = null, string supplier = "")
        => DocumentRule.New(Guid.NewGuid(), Guid.NewGuid(), new DocumentRuleData(kind, supplier, "", "", "",
            new DocumentRuleParams { Match = match, SubCategoryId = sub?.Id }.ToJson()), DateTime.UtcNow);

    private sealed record Outcome(MovementDraftOutput Draft, DraftQuestionOutput? Question, IReadOnlyList<Guid> Rules);

    private static Outcome Read(ProposedMovement proposal, ExtractionContext? context = null, params DocumentRule[] rules)
    {
        context ??= All;
        var ruled = DocumentRules.Apply(proposal, rules, [], context);
        var draft = MovementDraftBuilder.Build(ruled, context).Draft;
        return new Outcome(draft, OddItems.Question(ruled.Proposal, draft, context), [.. ruled.Rules.Select(r => r.Id)]);
    }

    [Fact]
    public void PerfumeInTheSupermarket_IsAskedAbout_AndTheDraftStaysAsRead()
    {
        var (draft, question, _) = Read(Perfume);

        question.Should().NotBeNull();
        question!.Group.Should().Be("cosmetics");
        question.Value.Should().Be(27.90m);
        question.Items.Should().Equal(new DraftQuestionItemOutput("PERFUME FLOR", 20m), new DraftQuestionItemOutput("BATOM", 7.90m));
        question.SubCategory!.Name.Should().Be("Perfumes");
        question.GiftSubCategory!.Name.Should().Be("Lembranças", "the default category is known by its id, whatever its name");
        draft.SubCategory!.Name.Should().Be("Supermercado");
        draft.Lines.Should().BeNull();
        JsonSerializer.Serialize(draft).Should().NotContain("PERFUME FLOR", "the draft is kept in plain text");
    }

    [Fact]
    public void OnlyOneQuestion_AboutTheGroupThatCostTheMost()
        => Read(Purchase(Item("CARRINHO", ItemGroups.Toys, 12m, Toys), Item("PERFUME", ItemGroups.Cosmetics, 20m, Beauty)))
            .Question!.Group.Should().Be("cosmetics");

    [Theory]
    [InlineData(4.99, 10)] // less than 5
    [InlineData(9.99, 50)] // less than a fifth of the purchase
    [InlineData(60, 50)] // more than the purchase: a wrong reading
    [InlineData(-10, 20)]
    public void SmallOrImpossibleAmounts_AreNotAskedAbout(double item, double total)
        => Read(Purchase(Item("PERFUME", ItemGroups.Cosmetics, (decimal)item, Beauty)) with { Amount = (decimal)total }).Question.Should().BeNull();

    [Fact]
    public void PlainPurchases_AndUnknownGroups_AreNotAskedAbout()
    {
        Read(Purchase()).Question.Should().BeNull();
        Read(Perfume with { OddItems = null }).Question.Should().BeNull();
        Read(Purchase(Item("PNEU", "tyres", 30m))).Question.Should().BeNull();
        Read(Purchase(Item(" ", ItemGroups.Toys, 30m, Toys))).Question.Should().BeNull();
    }

    [Fact]
    public void NothingIsAsked_WhenHowTheItemsWerePaidIsNotKnown()
    {
        Read(Perfume with { Discount = new ProposedDiscount { Amount = 5, Kind = "store_balance" } }).Question.Should().BeNull();
        Read(Perfume with { Payments = [new() { PaymentMethodId = Debit.Id.ToString(), Amount = 30 }, new() { Amount = 20 }] }).Question.Should().BeNull();
        Read(Perfume with { InstallmentPlan = [new() { Date = "2026-12-23", Amount = 25 }, new() { Date = "2027-01-23", Amount = 25 }] }).Question.Should().BeNull();
        Read(Perfume with { Type = "income" }).Question.Should().BeNull();
        Read(Perfume with { Confidence = new ProposedConfidence { Amount = 0.1 } }).Question.Should().BeNull("there is no value to split");
    }

    [Fact]
    public void TheAnswersOffered_AreTheCategoriesTheAccountHas()
    {
        Read(Perfume, Context(Groceries, Beauty)).Question!.GiftSubCategory.Should().BeNull();
        Read(Perfume, Context(Groceries, Gifts)).Question!.SubCategory.Should().BeNull();
        Read(Perfume, Context(Groceries)).Question.Should().BeNull("no answer would change anything");
        Read(Perfume, Context(Groceries, Beauty, Sub("Presentes"))).Question!.GiftSubCategory!.Name.Should().Be("Presentes");
        Read(Perfume, Context(Groceries, Beauty, Gifts with { ValidTo = new DateOnly(2026, 11, 30) })).Question!.GiftSubCategory
            .Should().BeNull("it was no longer in use in the month of the purchase");
    }

    [Fact]
    public void AlreadyAGift_OrPetFoodInItsCategory_IsNotAskedAbout()
    {
        Read(Perfume with { SubCategoryId = Gifts.Id.ToString() }).Question.Should().BeNull();
        var food = Purchase(Item("RACAO", ItemGroups.Pets, 30m, Pets));
        Read(food).Question!.GiftSubCategory.Should().BeNull("pet food is not a present");
        Read(food with { SubCategoryId = Pets.Id.ToString() }).Question.Should().BeNull();
    }

    [Fact]
    public void ARuleForTheGroup_SeparatesItsItems_InAnyStore_AndNothingIsAsked()
    {
        var rule = Rule(DocumentRuleKinds.ItemGroup, ItemGroups.Cosmetics, Beauty);

        var (draft, question, rules) = Read(Perfume, null, rule);

        draft.Lines!.Select(l => (l.SubCategory!.Name, l.Value)).Should().Equal(("Perfumes", 27.90m), ("Supermercado", 22.10m));
        draft.Lines!.Should().OnlyContain(l => l.Label == null, "the draft is kept in plain text");
        draft.Lines!.Sum(l => l.Value).Should().Be(draft.Value);
        rules.Should().Equal(rule.Id);
        question.Should().BeNull();
    }

    [Fact]
    public void ARuleForTheGroup_TakesThePurchase_WhenItHasNothingElse()
    {
        var (draft, _, rules) = Read(Perfume with { Amount = 27.91m }, null, Rule(DocumentRuleKinds.ItemGroup, ItemGroups.Cosmetics, Beauty));

        draft.Lines.Should().BeNull();
        draft.SubCategory!.Name.Should().Be("Perfumes");
        rules.Should().HaveCount(1);
    }

    [Fact]
    public void ARuleWithoutACategory_OnlyStopsTheQuestion_OfThatGroup()
    {
        var both = Purchase(Item("CARRINHO", ItemGroups.Toys, 12m, Toys), Item("PERFUME", ItemGroups.Cosmetics, 20m, Beauty));

        var (draft, question, rules) = Read(both, null, Rule(DocumentRuleKinds.ItemGroup, ItemGroups.Cosmetics));

        draft.SubCategory!.Name.Should().Be("Supermercado");
        question!.Group.Should().Be("toys");
        rules.Should().BeEmpty("nothing of the draft changed");
    }

    [Fact]
    public void ARuleWhoseCategoryIsGone_IsAskedAboutAgain()
        => Read(Perfume, null, Rule(DocumentRuleKinds.ItemGroup, ItemGroups.Cosmetics, Sub("Apagada"))).Question.Should().NotBeNull();

    [Fact]
    public void WithoutASureCategoryForTheRest_TheRuleSeparatesNothing()
    {
        var rule = Rule(DocumentRuleKinds.ItemGroup, ItemGroups.Cosmetics, Beauty);

        Read(Perfume with { SubCategoryId = null }, null, rule).Rules.Should().BeEmpty();
        Read(Perfume with { Confidence = new ProposedConfidence { Category = 0.3 } }, null, rule).Rules.Should().BeEmpty();
    }

    [Fact]
    public void TheRuleOfTheSupplier_Wins()
    {
        var single = Rule(DocumentRuleKinds.SingleLine, supplier: "Super Bom");

        var (draft, question, rules) = Read(Perfume, null, single, Rule(DocumentRuleKinds.ItemGroup, ItemGroups.Cosmetics, Beauty));

        draft.SubCategory!.Name.Should().Be("Supermercado");
        draft.Lines.Should().BeNull();
        question.Should().BeNull();
        rules.Should().Equal(single.Id);
    }

    [Fact]
    public void TheSchema_StaysWithinTheLimitOfTheApi_AndTheItemsAreNeverNull()
    {
        var schema = JsonSerializer.Serialize(AnthropicDocumentExtractor.Schema);

        (schema.Split("\"null\"").Length - 1).Should().BeLessThanOrEqualTo(16);
        using var parsed = JsonDocument.Parse(schema);
        parsed.RootElement.GetProperty("properties").GetProperty("oddItems").GetProperty("type").GetString().Should().Be("array");
        parsed.RootElement.GetProperty("required").EnumerateArray().Select(e => e.GetString()).Should().Contain("oddItems");
    }
}
