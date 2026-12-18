using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.MovementTypes;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>A payslip: gross income split in its items + one expense per deduction "withheld at source".</summary>
public sealed class PayslipDraftTests : IAsyncLifetime
{
    private static readonly Guid Salary = Guid.NewGuid(), Meal = Guid.NewGuid(), Tax = Guid.NewGuid(), Health = Guid.NewGuid();
    private static readonly Guid Transfer = Guid.NewGuid(), Withheld = Guid.NewGuid();

    private static ExtractionContext Context(bool withWithheldMethod = true) => new("EUR", new DateOnly(2026, 10, 25),
        [
            new ContextSubCategory(Salary, "Salário", Guid.NewGuid(), "Renda", "income", null, null),
            new ContextSubCategory(Meal, "Subsídio de alimentação", Guid.NewGuid(), "Renda", "income", null, null),
            new ContextSubCategory(Tax, "IRS", Guid.NewGuid(), "Impostos", "expense", null, null),
            new ContextSubCategory(Health, "Seguro saúde", Guid.NewGuid(), "Saúde", "expense", null, null),
        ],
        withWithheldMethod
            ? [new ContextPaymentMethod(Transfer, "Transferência", 5, "transfer", null, null, null),
                new ContextPaymentMethod(Withheld, "Retido na fonte", 8, "withheld_at_source", null, null, null)]
            : [new ContextPaymentMethod(Transfer, "Transferência", 5, "transfer", null, null, null)],
        []);

    private static ProposedMovement Payslip(decimal net = 2611.14m) => new()
    {
        DocumentType = "payslip",
        Type = "income",
        Name = "KEENFINITY, S.A.",
        Amount = 3500,
        Currency = "EUR",
        PaidDate = "2026-10-22",
        PaymentMethodId = Transfer.ToString(),
        Lines =
        [
            new() { Label = "Vencimento base", SubCategoryId = Salary.ToString(), Amount = 3200 },
            new() { Label = "Subsídio de alimentação", SubCategoryId = null, Amount = 300 },
        ],
        Withholdings =
        [
            new() { Label = "IRS", SubCategoryId = Tax.ToString(), Amount = 600 },
            new() { Label = "Segurança Social", SubCategoryId = null, Amount = 238.86m },
            new() { Label = "Seguro saúde", SubCategoryId = Salary.ToString(), Amount = 50 },
        ],
        NetAmount = net,
        RepeatMonthly = true,
    };

    [Fact]
    public void Builder_KeepsGrossItemsAndDeductions_AndChecksTheNet()
    {
        var result = MovementDraftBuilder.Build(Payslip(), Context());
        var draft = result.Draft;

        draft.DocumentType.Should().Be("payslip");
        draft.Kind.Should().Be("income");
        draft.Value.Should().Be(3500);
        draft.Lines!.Select(l => l.SubCategory?.Name).Should().Equal("Salário", null);
        draft.Withholdings!.Select(w => w.Value).Should().Equal(600, 238.86m, 50);
        draft.Withholdings![0].SubCategory!.Name.Should().Be("IRS");
        draft.Withholdings![2].SubCategory.Should().BeNull("an income subcategory cannot hold a deduction");
        draft.NetValue.Should().Be(2611.14m);
        draft.WithholdingPaymentMethod!.Name.Should().Be("Retido na fonte");
        draft.AiFields.Should().Contain("withholdings");
        result.WarningCodes.Should().BeEmpty();
    }

    [Fact]
    public void Builder_WarnsWhenTotalsDoNotMatch_OrThereIsNoWithheldMethod()
    {
        MovementDraftBuilder.Build(Payslip(net: 2600), Context()).WarningCodes.Should().Contain(MovementDraftBuilder.Warnings.PayslipTotalsMismatch);
        var noMethod = MovementDraftBuilder.Build(Payslip(), Context(withWithheldMethod: false));
        noMethod.WarningCodes.Should().Contain(MovementDraftBuilder.Warnings.NoWithheldMethod);
        noMethod.Draft.WithholdingPaymentMethod.Should().BeNull();
    }

    [Fact]
    public void Builder_KeepsTheInstallmentPlanOfAStatement_OnlyWhenEveryLineCanBeRead()
    {
        var statement = Payslip() with
        {
            DocumentType = "other", Type = "expense", Name = "Revolut 4091 Dublin", Amount = 500, Lines = null, Withholdings = null,
            InstallmentPlan = [new() { Date = "2026-03-02", Amount = 44.33m }, new() { Date = "2026-03-09", Amount = 44.26m }],
        };

        var draft = MovementDraftBuilder.Build(statement, Context()).Draft;
        var broken = MovementDraftBuilder.Build(statement with { InstallmentPlan = [new() { Date = "?", Amount = 1 }, new() { Date = "2026-03-09", Amount = 1 }] }, Context());

        draft.InstallmentPlan!.Select(r => (r.Date.Day, r.Value)).Should().Equal((2, 44.33m), (9, 44.26m));
        broken.Draft.InstallmentPlan.Should().BeNull();
    }

    [Fact]
    public void Builder_OtherDocuments_HaveNoWithholdings()
    {
        var bill = Payslip() with { DocumentType = "invoice", Type = "expense", Lines = null };
        MovementDraftBuilder.Build(bill, Context()).Draft.Withholdings.Should().BeNull();
    }

    // ---------------- endpoint ----------------

    private sealed class PayslipExtractor : IDocumentExtractor
    {
        public bool IsConfigured => true;

        public Task<ExtractionResult> ExtractAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken)
        {
            string? Sub(string name) => context.SubCategories.FirstOrDefault(s => s.Name == name)?.Id.ToString();
            var proposal = Payslip() with
            {
                PaymentMethodId = context.PaymentMethods.First(m => m.Kind == 5).Id.ToString(),
                Lines = [new() { Label = "Base", SubCategoryId = Sub("Salário"), Amount = 3200 }, new() { Label = "Sub. alim.", SubCategoryId = Sub("Alimentação"), Amount = 300 }],
                Withholdings =
                [
                    new() { Label = "IRS", SubCategoryId = Sub("IRS"), Amount = 600 },
                    new() { Label = "Segurança Social", SubCategoryId = Sub("Segurança Social"), Amount = 238.86m },
                    new() { Label = "Seguro saúde", SubCategoryId = Sub("Seguro saúde"), Amount = 50 },
                ],
            };
            return Task.FromResult(new ExtractionResult(ExtractionStatus.Ok, proposal, 100, 50, "fake"));
        }
    }

    private readonly AccountsApiFactory _factory = new();

    public PayslipDraftTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IDocumentExtractor>();
        _ = services.AddSingleton<IDocumentExtractor, PayslipExtractor>();
    };

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan with
    {
        Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits.AiImportsMonthly] = null },
    });

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task SavingThePayslip_CreatesIncomePlusDeductions_AllOrNothing_Once()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync("EUR");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var taxes = await CreateCategoryAsync(owner, accountId, "Impostos");
        foreach (var name in new[] { "Salário", "Alimentação" })
        {
            _ = await CreateSubCategoryAsync(owner, accountId, income.Id, name);
        }

        foreach (var name in new[] { "IRS", "Segurança Social", "Seguro saúde" })
        {
            _ = await CreateSubCategoryAsync(owner, accountId, taxes.Id, name);
        }

        _ = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Transferência", Kind = 5 });
        _ = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Retido na fonte", Kind = 8 });

        var file = new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 payslip /Type /Page"));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var draft = await ReadAsync<AiDraftOutput>(await owner.PostAsync($"v1/account/{accountId}/financial-movement/ai-draft",
            new MultipartFormDataContent { { file, "file", "payslip.pdf" } }, TestContext.Current.CancellationToken));
        var d = draft.Draft;
        d.Withholdings.Should().HaveCount(3);
        d.WithholdingPaymentMethod.Should().NotBeNull();

        var date = d.Date!.Value;
        var movements = new List<RegisterFinancialMovementInput>
        {
            new()
            {
                Date = date, Name = d.Name, Value = d.Value!.Value, PaymentMethodId = Guid.Parse(d.PaymentMethod!.Id), StatusId = 1,
                Lines = d.Lines!.Select(l => new MovementLineInput(Guid.Parse(l.SubCategory!.Id), l.Value)).ToList(),
                RepeatMonthly = true,
            },
        };
        movements.AddRange(d.Withholdings!.Select(w => new RegisterFinancialMovementInput
        {
            Date = date, Name = w.Label, Value = w.Value, SubCategoryId = Guid.Parse(w.SubCategory!.Id),
            PaymentMethodId = Guid.Parse(d.WithholdingPaymentMethod!.Id), StatusId = 1, RepeatMonthly = true,
        }));
        var url = $"v1/account/{accountId}/financial-movement/ai-draft/{draft.DraftId}/movements";

        // one invalid row (no subcategory) and nothing is saved
        var broken = movements.Select((m, i) => i == 3 ? m with { SubCategoryId = Guid.NewGuid() } : m).ToList();
        (await owner.PostAsJsonAsync(url, new AiDraftMovementsInput { Movements = broken }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await MonthAsync(owner, accountId, date)).Should().BeEmpty();

        var saved = await ReadAsync<ImportResultOutput>(await owner.PostAsJsonAsync(url, new AiDraftMovementsInput { Movements = movements },
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        saved.Imported.Should().Be(4);
        saved.MovementIds.Should().HaveCount(4);

        // one row: what arrives, with the deductions inside; totals by category stay gross and deductions
        var items = await MonthAsync(owner, accountId, date);
        var row = items.Should().ContainSingle().Subject;
        row.Origin.Should().Be("pdf_import_ai");
        row.Value.Should().Be(3500);
        row.Split!.Count.Should().Be(2);
        row.Attachments.Should().ContainSingle();
        row.Payslip!.Net.Should().Be(2611.14m);
        row.Payslip.Deductions!.Select(x => x.Value).Should().Equal(600, 238.86m, 50);
        var expenses = await MonthAsync(owner, accountId, date, "&type=expense");
        expenses.Should().HaveCount(3).And.OnlyContain(x => x.Payslip!.Id == row.Payslip.Id && x.Payslip.Net == null);

        // "repeat every month": the next payslip is one row too (created asynchronously by ImportedRecurrencesHandler)
        var later = DateTime.UtcNow > date.AddMonths(1) ? DateTime.UtcNow : date.AddMonths(1);
        List<FinancialMovementOutput> nextMonth = [];
        for (var attempt = 0; attempt < 100 && nextMonth.Count == 0; attempt++)
        {
            nextMonth = await MonthAsync(owner, accountId, later);
            if (nextMonth.Count == 0)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }
        }
        var next = nextMonth.Should().ContainSingle().Subject;
        next.Payslip!.Id.Should().NotBe(row.Payslip.Id);
        next.Payslip.Net.Should().Be(2611.14m);

        // deleting any of its movements deletes the payslip; restoring brings all of it back
        var url2 = $"v1/account/{accountId}/financial-movement";
        (await owner.DeleteAsync($"{url2}/{row.Payslip.Deductions![0].Id}", TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await MonthAsync(owner, accountId, date)).Should().BeEmpty();
        (await owner.PostAsync($"{url2}/{row.Id}/restore", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await MonthAsync(owner, accountId, date)).Should().ContainSingle().Which.Payslip!.Deductions.Should().HaveCount(3);

        // the draft is gone: saving again is refused, nothing doubled
        (await ErrorAsync(await owner.PostAsJsonAsync(url, new AiDraftMovementsInput { Movements = movements }, ComponentTestJson.Options, TestContext.Current.CancellationToken)))
            .Code.Should().Be(16_072);
        (await MonthAsync(owner, accountId, date)).Should().ContainSingle();
    }

    private static async Task<List<FinancialMovementOutput>> MonthAsync(HttpClient client, Guid accountId, DateTime month, string filter = "")
    {
        var body = await client.GetStringAsync($"v1/account/{accountId}/financial-movement?year={month.Year}&month={month.Month}{filter}");
        using var document = JsonDocument.Parse(body);
        return JsonSerializer.Deserialize<List<FinancialMovementOutput>>(document.RootElement.GetProperty("data").GetProperty("items").GetRawText(),
            ComponentTestJson.Options)!;
    }
}
