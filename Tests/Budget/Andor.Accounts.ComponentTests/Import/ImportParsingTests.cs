using Andor.Accounts.Application.Import;
using Andor.Accounts.Infrastructure.Import;
using FluentAssertions;

namespace Andor.Accounts.ComponentTests.Import;

/// <summary>Pure rules of the import: cells, names and the preview of one row.</summary>
public sealed class ImportParsingTests
{
    private static SpreadsheetCell Text(string text) => new(text);

    [Theory]
    [InlineData("08/09/2026", 2026, 9, 8)]
    [InlineData("2026-09-08", 2026, 9, 8)]
    [InlineData("8/9/2026", 2026, 9, 8)]
    [InlineData("08/09/2026 00:00:00", 2026, 9, 8)]
    public void Dates_TextAndIso(string text, int year, int month, int day)
        => ImportParsing.Date(Text(text)).Should().Be(new DateOnly(year, month, day));

    [Fact]
    public void Dates_ExcelCell_OleNumber_AndInvalidDay()
    {
        ImportParsing.Date(new SpreadsheetCell("x", new DateTime(2026, 9, 8))).Should().Be(new DateOnly(2026, 9, 8));
        ImportParsing.Date(new SpreadsheetCell("46273", null, new DateTime(2026, 9, 8).ToOADate())).Should().Be(new DateOnly(2026, 9, 8));
        ImportParsing.Date(Text("31/09/2026")).Should().BeNull();
        ImportParsing.Date(Text("amanhã")).Should().BeNull();
    }

    [Theory]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("95,00", 95)]
    [InlineData("R$ 8.500,00", 8500)]
    [InlineData("1.234", 1234)]
    [InlineData("-86,40", -86.40)]
    public void Values_InTheThreeFormats(string text, double expected)
        => ImportParsing.Value(Text(text)).Should().Be((decimal)expected);

    [Fact]
    public void Values_NumberCell_AndGarbage()
    {
        ImportParsing.Value(new SpreadsheetCell("95.5", null, 95.5)).Should().Be(95.5m);
        ImportParsing.Value(Text("abc")).Should().BeNull();
    }

    [Fact]
    public void Names_NormalizedOnlyToCompare()
    {
        MovementNames.Normalize("Mercadona *1234  Lisboa").Should().Be("MERCADONA LISBOA");
        MovementNames.Normalize("Pão de Açúcar").Should().Be("PAO DE ACUCAR");
        MovementNames.Fold(" Comunicação ").Should().Be("COMUNICACAO");
    }

    private static readonly Guid Telecom = Guid.NewGuid(), Internet = Guid.NewGuid(), Tv = Guid.NewGuid();
    private static readonly Guid Income = Guid.NewGuid(), Salary = Guid.NewGuid();
    private static readonly Guid Debit = Guid.NewGuid(), Card = Guid.NewGuid(), Old = Guid.NewGuid(), Invoice = Guid.NewGuid();

    private static ImportContext Context(Dictionary<string, NameHistory>? history = null) => new(
        "Oliveira", "BRL",
        [new ImportCategory(Telecom, "Comunicação", "expense", 1), new ImportCategory(Income, "Renda", "income", 2)],
        [
            new ImportSubCategory(Internet, "Internet", Telecom, "Comunicação", "expense", 1),
            new ImportSubCategory(Tv, "TV a Cabo", Telecom, "Comunicação", "expense", 2),
            new ImportSubCategory(Salary, "Salário", Income, "Renda", "income", 1),
        ],
        [
            new ImportPaymentMethod(Debit, "Débito automático", 6, "automatic_debit", true, null),
            new ImportPaymentMethod(Card, "Nubank", 3, "credit", true, 18),
            new ImportPaymentMethod(Old, "Cheque", 1, "cash", false, null),
            new ImportPaymentMethod(Invoice, "payment_method_invoice_payment", 9, "invoice_payment", true, null),
        ],
        history ?? new Dictionary<string, NameHistory>(),
        new Dictionary<Guid, int> { [Tv] = 7, [Internet] = 2 });

    private static SpreadsheetContent Content(params (int Line, Dictionary<string, string> Cells)[] rows)
        => new(SpreadsheetError.None, "pt-BR",
            rows.Select(r => new SpreadsheetRow(r.Line, r.Cells.ToDictionary(kv => kv.Key, kv => new SpreadsheetCell(kv.Value)))).ToList(),
            [], ImportLanguages.Vocabulary);

    private static Dictionary<string, string> Row(string date = "08/09/2026", string name = "MEO", string value = "95,00", string type = "Despesa",
        string category = "Comunicação", string sub = "Internet", string payment = "Débito automático", string status = "", string description = "")
        => new()
        {
            [ImportColumns.Date] = date, [ImportColumns.Name] = name, [ImportColumns.Value] = value, [ImportColumns.Type] = type,
            [ImportColumns.Category] = category, [ImportColumns.SubCategory] = sub, [ImportColumns.Payment] = payment,
            [ImportColumns.Status] = status, [ImportColumns.Description] = description,
        };

    private static readonly DateOnly Today = new(2026, 9, 20);

    private static Contracts.FinancialMovements.Import.ImportPreviewRowOutput One(Dictionary<string, string> row, ImportContext? context = null,
        IReadOnlyList<ExistingMovement>? existing = null)
        => ImportPreviewBuilder.Build("x.xlsx", Content((2, row)), context ?? Context(), existing ?? [], Today).Rows.Single();

    [Fact]
    public void ReadyRow()
    {
        var row = One(Row());

        row.Errors.Should().BeEmpty();
        row.SubCategory!.Id.Should().Be(Internet.ToString());
        row.PaymentMethod!.Kind.Should().Be("automatic_debit");
        row.Status.Should().Be("realized");
        row.Date.Should().Be("2026-09-08");
    }

    [Fact]
    public void EnglishAndSpanishValues_AreRecognised()
    {
        One(Row(type: "Expense", status: "Planned")).Status.Should().Be("planned");
        One(Row(type: "Gasto")).Type.Should().Be("expense");
        One(Row(type: "Income", category: "Renda", sub: "Salário")).Errors.Should().BeEmpty();
    }

    [Fact]
    public void EmptySubCategory_TakesTheMostUsedOfTheCategory_AsAuto()
    {
        var row = One(Row(sub: ""));

        row.SubCategory!.Id.Should().Be(Tv.ToString());
        row.SubCategoryAuto.Should().BeTrue();
    }

    [Fact]
    public void NoCategoryNorPayment_SuggestedByTheName()
    {
        var history = new Dictionary<string, NameHistory> { ["MEO"] = new(Internet, Debit, 4) };

        var row = One(Row(name: "meo *12345", category: "", sub: "", payment: ""), Context(history));

        row.Errors.Should().BeEmpty();
        row.SubCategoryAuto.Should().BeTrue();
        row.PaymentMethodAuto.Should().BeTrue();
        row.SubCategory!.Id.Should().Be(Internet.ToString());

        One(Row(category: "", sub: "", payment: "")).Errors.Select(e => e.Code).Should().Contain(["no_category", "no_payment"]);
    }

    [Fact]
    public void Errors_ByField()
    {
        One(Row(date: "31/09/2026")).Errors.Should().Contain(e => e.Code == "invalid_date");
        One(Row(category: "Lazer")).Errors.Should().Contain(e => e.Code == "category_not_found");
        One(Row(sub: "Salário")).Errors.Should().Contain(e => e.Code == "subcategory_wrong_category");
        One(Row(type: "Receita")).Errors.Should().Contain(e => e.Code == "subcategory_wrong_type");
        One(Row(payment: "Cheque")).Errors.Should().Contain(e => e.Code == "payment_inactive");
        One(Row(payment: "Pagamento de fatura")).Errors.Should().Contain(e => e.Code == "invoice_payment_not_allowed");
        One(Row(payment: "Bitcoin")).Errors.Should().Contain(e => e.Code == "payment_not_found");
        One(Row(value: "0")).Errors.Should().Contain(e => e.Code == "invalid_value");
        One(Row(type: "")).Errors.Should().Contain(e => e.Code == "type_required");
        One(Row(type: "Transferência")).Errors.Should().Contain(e => e.Code == "transfer_not_importable");
        One(Row(type: "Transfer")).Type.Should().Be("expense", "the row keeps a valid type for the review page");
        One(Row(name: "")).Errors.Should().Contain(e => e.Code == "name_required");
    }

    [Fact]
    public void NegativeValue_WithoutType_IsAnExpense()
    {
        var row = One(Row(value: "-86,40", type: ""));

        row.Type.Should().Be("expense");
        row.Value.Should().Be(86.40m);
        row.Errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Crédito Nubank")]
    [InlineData("Credit Nubank")]
    [InlineData("nubank")]
    public void Card_ByLabelOrName_InvoiceByTheClosingDay_StatusByTheDate(string label)
    {
        var row = One(Row(date: "19/09/2026", payment: label, status: "Previsto"));

        row.PaymentMethod!.Kind.Should().Be("credit");
        row.Invoice!.Month.Should().Be(10);
        row.Status.Should().Be("realized");
        One(Row(date: "18/09/2026", payment: label)).Invoice!.Month.Should().Be(9);
    }

    [Fact]
    public void Status_EmptyFromTheDate()
    {
        One(Row(date: "25/09/2026")).Status.Should().Be("planned");
        One(Row(date: "20/09/2026")).Status.Should().Be("realized");
    }

    [Fact]
    public void Duplicates_InTheAccount_AndInTheFile_AndExamplesSkipped()
    {
        var existing = new[] { new ExistingMovement(Guid.NewGuid(), new DateOnly(2026, 9, 8), "MEO", "MEO", 95) };
        var example = ImportTexts.Embedded["pt-BR"].Examples[0];
        var exampleRow = ImportPreviewBuilder.ColumnsInOrder.Select((k, i) => (k, example[i])).ToDictionary(x => x.k, x => x.Item2);

        var preview = ImportPreviewBuilder.Build("x.xlsx",
            Content((2, Row()), (3, Row(name: "NET", value: "10")), (4, Row(name: "net", value: "10,00")), (5, exampleRow)), Context(), existing, Today);

        preview.Rows.Should().HaveCount(3);
        preview.Rows[0].DuplicateOf!.Id.Should().Be(existing[0].Id.ToString());
        preview.Rows[1].DuplicateOf.Should().BeNull();
        preview.Rows[2].DuplicateOf!.Line.Should().Be(3);
        preview.Summary.Should().Be(new Contracts.FinancialMovements.Import.ImportPreviewSummaryOutput(3, 0, 0, 2, 1, -10));
    }

    [Fact]
    public void ARowOutsideThePeriodOfItsSubCategoryOrMethod_IsFlagged()
    {
        var context = Context();
        context = context with
        {
            SubCategories = [.. context.SubCategories.Select(x => x.Id == Internet ? x with { ValidTo = new DateOnly(2025, 12, 1) } : x)],
            PaymentMethods = [.. context.PaymentMethods.Select(x => x.Id == Debit ? x with { ValidFrom = new DateOnly(2027, 1, 1) } : x)],
        };

        var row = One(Row(), context);

        row.Errors.Select(x => x.Code).Should().Contain(["subcategory_outside_period", "payment_outside_period"]);
    }

    [Fact]
    public void TemplateNames_MatchTheirTranslations()
    {
        var context = Context() with
        {
            PaymentMethods = [new ImportPaymentMethod(Debit, "payment_method_d_automatic_debit", 6, "automatic_debit", true, null)],
        };
        var label = ImportTexts.Label("payment_method_d_automatic_debit", "pt-BR");

        label.Should().NotBe("payment_method_d_automatic_debit");
        One(Row(payment: label), context).PaymentMethod!.Id.Should().Be(Debit.ToString());
    }
}
