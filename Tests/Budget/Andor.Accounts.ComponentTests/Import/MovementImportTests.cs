using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.ComponentTests.Common;
using ClosedXML.Excel;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests.Import;

/// <summary>Spec "Importar movimentos": template of the account, preview and the all-or-nothing import.</summary>
public sealed class MovementImportTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Internet, string Salary, string Debit, string Card, string Old);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var telecom = await CreateCategoryAsync(owner, accountId, "Comunicação");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var internet = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "Internet");
        _ = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "TV a Cabo");
        var salary = await CreateSubCategoryAsync(owner, accountId, income.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito automático", Kind = 6 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 18, DueDay = 25 });
        var old = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Cheque", Kind = 1 });
        (await owner.PatchAsJsonAsync($"v1/account/{accountId}/payment-method/{old.Id}/active", new SetPaymentMethodActiveInput(false),
            ComponentTestJson.Options)).EnsureSuccessStatusCode();
        return new Budget(accountId, owner, internet.Id, salary.Id, debit.Id, card.Id, old.Id);
    }

    private static string Url(Budget b, string path = "") => $"v1/account/{b.AccountId}/financial-movement/import{path}";

    [Theory]
    [InlineData("pt-BR", "Movimentos", "Data", "Crédito Nubank")]
    [InlineData("en", "Transactions", "Date", "Credit Nubank")]
    [InlineData("es", "Movimientos", "Fecha", "Crédito Nubank")]
    public async Task Template_HasTheListsOfTheAccount(string lang, string sheet, string firstHeader, string cardLabel)
    {
        var b = await CreateAsync();

        var response = await b.Owner.GetAsync(Url(b, $"/template?lang={lang}"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentDisposition!.FileName!.Trim('"').Should().EndWith($"-{lang}.xlsx");
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)));
        var data = workbook.Worksheet(sheet);
        data.Cell(1, 1).GetString().Should().Be(firstHeader);
        workbook.DefinedNames.Select(n => n.Name).Should().Contain(["TYPES", "STATUSES", "CATEGORIES", "PAYMENTS", "SUB_1", "SUB_2"]);
        data.DataValidations.Should().Contain(v => v.Ranges.Any(r => r.RangeAddress.ToString() == "E2:E501"));
        data.DataValidations.Should().Contain(v => v.Ranges.Any(r => r.RangeAddress.ToString() == "F2:F501") && v.MinValue.Contains("INDIRECT"));

        var lists = workbook.Worksheets.Single(w => w.Visibility == XLWorksheetVisibility.VeryHidden);
        var categories = lists.Column(1).CellsUsed().Select(c => c.GetString()).ToList();
        categories.Should().Equal("Comunicação", "Renda");
        var payments = lists.Column(3).CellsUsed().Select(c => c.GetString()).ToList();
        payments.Should().Contain(["Débito automático", cardLabel]).And.NotContain("Cheque");
        payments.Should().NotContain(p => p.Contains("fatura", StringComparison.OrdinalIgnoreCase));
        workbook.Worksheets.Skip(1).First().CellsUsed().Should().Contain(c => c.GetString().Contains("BRL"));
    }

    [Fact]
    public async Task Template_Csv_HeaderWithBom_AndTheLanguageSeparator()
    {
        var b = await CreateAsync();

        var pt = await (await b.Owner.GetAsync(Url(b, "/template?format=csv&lang=pt-BR"), TestContext.Current.CancellationToken)).Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        var en = await (await b.Owner.GetAsync(Url(b, "/template?format=csv&lang=en"), TestContext.Current.CancellationToken)).Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);

        pt.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        Encoding.UTF8.GetString(pt[3..]).Should().StartWith("Data;Nome;Valor;Tipo");
        Encoding.UTF8.GetString(en[3..]).Should().StartWith("Date,Name,Amount,Type");
    }

    /// <summary>An English file, columns out of order, read by an account in Portuguese.</summary>
    private static byte[] EnglishWorkbook(params object?[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Transactions");
        string[] header = ["Name", "Date", "Amount", "Type", "Category", "Subcategory", "Payment", "Status", "Description"];
        for (var c = 0; c < header.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = header[c];
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 2, c + 1).Value = rows[r][c] switch
                {
                    null => Blank.Value,
                    DateTime d => d,
                    double n => n,
                    var other => other.ToString(),
                };
            }
        }

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static MultipartFormDataContent File(byte[] bytes, string name)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return new MultipartFormDataContent { { content, "file", name } };
    }

    private static DateTime Day(int daysAgo) => DateTime.UtcNow.Date.AddDays(-daysAgo);

    [Fact]
    public async Task Preview_ReadsAnyLanguage_SuggestsAndFindsDuplicates()
    {
        var b = await CreateAsync();
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = Day(3).AddHours(12), Name = "MEO", Value = 95, SubCategoryId = Guid.Parse(b.Internet), PaymentMethodId = Guid.Parse(b.Debit), StatusId = 1,
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var bytes = EnglishWorkbook(
            ["MEO", Day(3), 95.0, "Expense", "Comunicação", "Internet", "Débito automático", "Realized", null],
            ["meo", Day(33).ToString("yyyy-MM-dd"), "95.00", "Expense", null, null, null, null, "auto by name"],
            ["SALARY", Day(10).ToString("dd/MM/yyyy"), "8,500.00", "Income", "Renda", null, "Débito automático", null, null],
            ["FEIRA", Day(1), 73.8, "Expense", "Comunicação", "TV a Cabo", "Credit Nubank", "Planned", null],
            ["BAD", "31/09/2026", "10", "Expense", "Lazer", null, "Cheque", null, null]);

        var preview = await ReadAsync<ImportPreviewOutput>(await b.Owner.PostAsync(Url(b, "/preview"), File(bytes, "september.xlsx"), TestContext.Current.CancellationToken));

        preview.DetectedLanguage.Should().Be("en");
        preview.Rows.Should().HaveCount(5);
        preview.Rows[0].DuplicateOf!.Name.Should().Be("MEO");
        preview.Rows[1].SubCategoryAuto.Should().BeTrue();
        preview.Rows[1].PaymentMethodAuto.Should().BeTrue();
        preview.Rows[1].Errors.Should().BeEmpty();
        preview.Rows[2].Value.Should().Be(8500);
        preview.Rows[2].SubCategory!.Name.Should().Be("Salário");
        preview.Rows[2].SubCategoryAuto.Should().BeTrue();
        preview.Rows[3].Invoice.Should().NotBeNull();
        preview.Rows[3].Status.Should().Be("realized");
        preview.Rows[4].Errors.Select(e => e.Code).Should().Contain(["invalid_date", "category_not_found", "payment_inactive"]);
        preview.Rows[4].RawDate.Should().Be("31/09/2026");
        preview.Summary.Ready.Should().Be(3);
        preview.Summary.Duplicates.Should().Be(1);
        preview.Summary.WithErrors.Should().Be(1);
    }

    [Fact]
    public async Task Preview_RefusesBadFiles()
    {
        var b = await CreateAsync();

        (await ErrorAsync(await b.Owner.PostAsync(Url(b, "/preview"), File([1, 2, 3], "macro.xlsm"), TestContext.Current.CancellationToken))).Code.Should().Be(16_080);
        (await ErrorAsync(await b.Owner.PostAsync(Url(b, "/preview"), File(new byte[6 * 1024 * 1024], "big.csv"), TestContext.Current.CancellationToken))).Code.Should().Be(16_081);
        var many = Enumerable.Range(0, 501).Select(i => new object?[] { "X" + i, Day(1), 1.0, "Expense" }).ToArray();
        (await ErrorAsync(await b.Owner.PostAsync(Url(b, "/preview"), File(EnglishWorkbook(many), "many.xlsx"), TestContext.Current.CancellationToken))).Code.Should().Be(16_082);
        var missing = Encoding.UTF8.GetBytes("Nome;Descrição;Pagamento\nMEO;x;y\n");
        var (code, inner) = await ErrorAsync(await b.Owner.PostAsync(Url(b, "/preview"), File(missing, "missing.csv"), TestContext.Current.CancellationToken));
        code.Should().Be(16_083);
        (await ErrorAsync(await b.Owner.PostAsync(Url(b, "/preview"), File([0x50, 0x4B, 1, 2], "broken.xlsx"), TestContext.Current.CancellationToken))).Code.Should().Be(16_084);
    }

    [Fact]
    public async Task Preview_Csv_InPortuguese()
    {
        var b = await CreateAsync();
        var csv = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(
            "Data;Nome;Valor;Tipo;Categoria;Subcategoria;Pagamento;Status;Descrição\r\n" +
            $"{Day(2):dd/MM/yyyy};PADARIA;12,50;Despesa;Comunicação;Internet;Débito automático;Realizado;\r\n")).ToArray();

        var preview = await ReadAsync<ImportPreviewOutput>(await b.Owner.PostAsync(Url(b, "/preview"), File(csv, "padaria.csv"), TestContext.Current.CancellationToken));

        preview.DetectedLanguage.Should().Be("pt-BR");
        preview.Rows.Single().Errors.Should().BeEmpty();
        preview.Rows.Single().Value.Should().Be(12.5m);
    }

    private static ImportMovementRowInput Row(Budget b, int line, string name, decimal value, string? pm = null, string? sub = null, string type = "expense")
        => new()
        {
            Line = line, Date = Day(2), Name = name, Value = value, Type = type, SubCategoryId = Guid.Parse(sub ?? b.Internet),
            PaymentMethodId = Guid.Parse(pm ?? b.Debit),
        };

    private static Task<HttpResponseMessage> ImportAsync(Budget b, HttpClient client, string key, params ImportMovementRowInput[] rows)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url(b))
        {
            Content = JsonContent.Create(new ImportMovementsInput { FileName = "setembro.xlsx", Rows = rows.ToList() }, options: ComponentTestJson.Options),
        };
        request.Headers.Add("Idempotency-Key", key);
        return client.SendAsync(request);
    }

    private static async Task<List<FinancialMovementOutput>> MonthAsync(Budget b)
    {
        var body = await b.Owner.GetStringAsync($"v1/account/{b.AccountId}/financial-movement?year={Day(2).Year}&month={Day(2).Month}");
        using var document = JsonDocument.Parse(body);
        return JsonSerializer.Deserialize<List<FinancialMovementOutput>>(document.RootElement.GetProperty("data").GetProperty("items").GetRawText(),
            ComponentTestJson.Options)!;
    }

    [Fact]
    public async Task Import_SavesEverything_WithOriginBatchAuthorAndHistory_Idempotently()
    {
        var b = await CreateAsync();
        var key = Guid.NewGuid().ToString();

        var result = await ReadAsync<ImportResultOutput>(await ImportAsync(b, b.Owner, key,
            Row(b, 2, "MEO", 95), Row(b, 3, "FEIRA", 73.80m, pm: b.Card), Row(b, 4, "SALÁRIO", 8500, sub: b.Salary, type: "income")));

        result.Imported.Should().Be(3);
        result.CreditPurchases.Should().Be(1);
        result.Invoices.Should().ContainSingle().Which.Card.Should().Be("Nubank");
        var items = await MonthAsync(b);
        items.Should().HaveCount(3);
        items.Should().OnlyContain(x => x.Origin == "spreadsheet_import" && x.OriginDetail == "setembro.xlsx" && x.CreatedBy != null);
        var history = await ReadAsync<List<MovementHistoryEventOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{items[0].Id}/history", TestContext.Current.CancellationToken));
        history.Single().Origin.Should().Be("spreadsheet_import");

        var again = await ReadAsync<ImportResultOutput>(await ImportAsync(b, b.Owner, key, Row(b, 2, "MEO", 95)));
        again.BatchId.Should().Be(result.BatchId);
        (await MonthAsync(b)).Should().HaveCount(3);
    }

    [Fact]
    public async Task Import_OneInvalidRow_SavesNothing()
    {
        var b = await CreateAsync();

        var response = await ImportAsync(b, b.Owner, Guid.NewGuid().ToString(),
            Row(b, 2, "MEO", 95), Row(b, 3, "CHEQUE", 10, pm: b.Old), Row(b, 4, "ERRADO", 10, sub: b.Salary));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var errors = document.RootElement.GetProperty("data").GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("line").GetInt32());
        errors.Should().BeEquivalentTo([3, 4]);
        (await MonthAsync(b)).Should().BeEmpty();
    }

    [Fact]
    public async Task Import_NeedsTheKey_TheViewerCannot_NorAnotherAccount()
    {
        var b = await CreateAsync();
        var (viewer, _) = await Api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Viewer);
        var (_, outsider, _) = await Api.CreateBudgetAsync();

        (await ErrorAsync(await ImportAsync(b, b.Owner, "", Row(b, 2, "MEO", 95)))).Code.Should().Be(16_086);
        (await ImportAsync(b, viewer, Guid.NewGuid().ToString(), Row(b, 2, "MEO", 95))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync(Url(b, "/template"), TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsider.GetAsync(Url(b, "/template"), TestContext.Current.CancellationToken)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }
}
