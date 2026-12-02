using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Import;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using FluentAssertions;

namespace Andor.Accounts.ComponentTests.Import;

/// <summary>A statement read by the AI → the same preview as a spreadsheet ("Importar de PDF" in the list).</summary>
public sealed class StatementPreviewTests
{
    private static readonly Guid Food = Guid.NewGuid(), Supermarket = Guid.NewGuid(), Pharmacy = Guid.NewGuid();
    private static readonly Guid Income = Guid.NewGuid(), Transfer = Guid.NewGuid();
    private static readonly Guid DebitCard = Guid.NewGuid(), Card = Guid.NewGuid(), Inactive = Guid.NewGuid(), Invoice = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 11, 29);

    private static ImportContext Context(Dictionary<string, NameHistory>? history = null) => new(
        "Oliveira", "EUR",
        [new ImportCategory(Food, "Alimentação", "expense", 1), new ImportCategory(Income, "Renda", "income", 2)],
        [
            new ImportSubCategory(Supermarket, "Supermercado", Food, "Alimentação", "expense", 1),
            new ImportSubCategory(Pharmacy, "Farmácia", Food, "Alimentação", "expense", 2),
            new ImportSubCategory(Transfer, "Transferência recebida", Income, "Renda", "income", 1),
        ],
        [
            new ImportPaymentMethod(DebitCard, "Cartão de débito", 2, "debit", true, null),
            new ImportPaymentMethod(Card, "Classic CEMG", 3, "credit", true, 9),
            new ImportPaymentMethod(Inactive, "Cheque", 1, "cash", false, null),
            new ImportPaymentMethod(Invoice, "payment_method_invoice_payment", 9, "invoice_payment", true, null),
        ],
        history ?? new Dictionary<string, NameHistory>(),
        new Dictionary<Guid, int>());

    private static ProposedStatementRow Row(string date = "2026-10-02", string name = "CONTINENTE", decimal amount = 32.73m, string type = "expense",
        Guid? sub = null, Guid? method = null, string? description = null)
        => new()
        {
            Date = date, Name = name, Amount = amount, Type = type, Description = description,
            SubCategoryId = sub?.ToString(), PaymentMethodId = method?.ToString(),
        };

    private static ImportPreviewOutput Build(ProposedStatement statement, ImportContext? context = null, IReadOnlyList<ExistingMovement>? existing = null)
        => StatementPreviewBuilder.Build(new StatementReading(statement, "extrato.pdf", new AiUsageOutput(3, 20)), context ?? Context(),
            existing ?? [], Today);

    private static ProposedStatement Bank(params ProposedStatementRow[] rows) => new() { DocumentType = "bank_statement", Rows = [.. rows] };

    [Fact]
    public void BankStatement_ReadyRows_WithTheAiSuggestions()
    {
        var preview = Build(Bank(
            Row(sub: Supermarket, method: DebitCard),
            Row("2026-10-05", "TR-IPS-Lucas", 100m, "income", Transfer, DebitCard)));

        preview.Source.Should().Be(ImportSources.Statement);
        preview.DocumentType.Should().Be("bank_statement");
        preview.Usage!.Used.Should().Be(3);
        preview.FileName.Should().Be("extrato.pdf");
        preview.Rows.Select(r => r.Line).Should().Equal(1, 2);
        preview.Rows.Should().AllSatisfy(r => r.Errors.Should().BeEmpty());
        preview.Rows[0].SubCategory!.Id.Should().Be(Supermarket.ToString());
        preview.Rows[0].SubCategoryAuto.Should().BeTrue();
        preview.Rows[0].PaymentMethod!.Kind.Should().Be("debit");
        preview.Rows[0].Status.Should().Be("realized");
        preview.Rows[1].Type.Should().Be("income");
        preview.Summary.Ready.Should().Be(2);
        preview.Summary.Net.Should().Be(100m - 32.73m);
    }

    [Fact]
    public void AiIdsOutsideTheAccount_OrOfTheWrongType_FallBackToTheHistory_ElseErrors()
    {
        var history = new Dictionary<string, NameHistory> { ["MERCADONA"] = new(Supermarket, DebitCard, 5) };
        var preview = Build(Bank(
            Row(name: "MERCADONA", sub: Transfer, method: Inactive), // income subcategory on an expense; inactive method
            Row(name: "UNIFERRAZ", sub: Guid.NewGuid(), method: Invoice)), Context(history));

        var mercadona = preview.Rows[0];
        mercadona.SubCategory!.Id.Should().Be(Supermarket.ToString());
        mercadona.PaymentMethod!.Id.Should().Be(DebitCard.ToString());
        mercadona.Errors.Should().BeEmpty();

        preview.Rows[1].Errors.Select(e => e.Code).Should().BeEquivalentTo("no_category", "no_payment");
    }

    [Fact]
    public void CardStatement_EveryRowOnTheCard_WithItsInvoice()
    {
        var statement = new ProposedStatement
        {
            DocumentType = "card_statement",
            PaymentMethodId = Card.ToString(),
            Rows = [Row("2026-10-25", "CONTINENTE", 159.54m, sub: Supermarket, method: DebitCard), Row("2026-11-08", "PINGO DOCE", 5.67m, sub: Supermarket)],
        };

        var preview = Build(statement);

        preview.Rows.Should().AllSatisfy(r => r.PaymentMethod!.Id.Should().Be(Card.ToString()));
        preview.Rows[0].Invoice.Should().Be(new MovementInvoiceOutput(Card.ToString(), 2026, 11));
        preview.Rows[1].Invoice.Should().Be(new MovementInvoiceOutput(Card.ToString(), 2026, 11));
    }

    [Fact]
    public void Duplicates_OfAnExistingMovement_AndOfAnEarlierRow()
    {
        var existing = new List<ExistingMovement> { new(Guid.NewGuid(), new DateOnly(2026, 10, 2), "CONTINENTE", "CONTINENTE", 32.73m) };
        var preview = Build(Bank(
            Row(sub: Supermarket, method: DebitCard),
            Row("2026-10-01", "MGAM QUOTAS", 2m, sub: Supermarket, method: DebitCard),
            Row("2026-10-01", "MGAM QUOTAS", 2m, sub: Supermarket, method: DebitCard)), existing: existing);

        preview.Rows[0].DuplicateOf!.Id.Should().NotBeNull();
        preview.Rows[1].DuplicateOf.Should().BeNull();
        preview.Rows[2].DuplicateOf!.Line.Should().Be(2);
        preview.Summary.Duplicates.Should().Be(2);
        preview.Summary.Ready.Should().Be(1);
    }

    [Fact]
    public void BadValues_AreErrorsToFix_AndLongTextIsCut()
    {
        var preview = Build(Bank(
            Row(date: "31/09/2026", sub: Supermarket, method: DebitCard),
            Row(amount: 0, sub: Supermarket, method: DebitCard),
            Row(name: new string('X', 200), description: new string('d', 900), amount: -12.345m, sub: Supermarket, method: DebitCard)));

        preview.Rows[0].Errors.Select(e => e.Code).Should().Equal("invalid_date");
        preview.Rows[0].RawDate.Should().Be("31/09/2026");
        preview.Rows[1].Errors.Select(e => e.Code).Should().Equal("invalid_value");
        preview.Rows[2].Errors.Should().BeEmpty();
        preview.Rows[2].Name.Should().HaveLength(StatementPreviewBuilder.MaxNameLength);
        preview.Rows[2].Description.Should().HaveLength(StatementPreviewBuilder.MaxDescriptionLength);
        preview.Rows[2].Value.Should().Be(12.35m);
    }

    [Fact]
    public void FutureDate_IsPlanned()
        => Build(Bank(Row(date: "2026-12-10", sub: Supermarket, method: DebitCard))).Rows.Single().Status.Should().Be("planned");
}
