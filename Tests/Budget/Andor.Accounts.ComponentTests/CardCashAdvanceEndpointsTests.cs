using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Dashboard;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Infrastructure;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Domain.ValuesObjects;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec transferencias: card cash advance (a transfer) and its fee through the movement endpoints.</summary>
public sealed class CardCashAdvanceEndpointsTests : IAsyncLifetime
{
    private static readonly int LastYear = DateTime.UtcNow.Year - 1;
    private static readonly DateTime Today = DateTime.UtcNow.Date.AddHours(12);
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, BudgetVsActualTests.Unlimited());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Market, string Salary, string Debit, string Card);

    /// <summary>A budget with the "bank-fees" template linked (seeded), a debit and a credit card closing on 10, due on 20.</summary>
    private async Task<Budget> CreateAsync(bool seedBankFees = true)
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        if (seedBankFees)
        {
            await SeedTemplatesAsync();
            (await owner.PostAsync($"v1/account/{accountId}/seed", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        var food = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Supermercado");
        var salary = await CreateSubCategoryAsync(owner, accountId, income.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 10, DueDay = 20 });
        return new Budget(accountId, owner, market.Id, salary.Id, debit.Id, card.Id);
    }

    /// <summary>The templates the seed links: "financial_services" › "bank-fees" and the invoice payment method.</summary>
    private async Task SeedTemplatesAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        if (!await context.Set<SubCategory>().AnyAsync(x => x.Name == SubCategory.BankFeesTemplateName))
        {
            var (_, category) = Category.New("financial_services", Description.Empty, MovementType.MoneySpending, null);
            var (_, sub) = SubCategory.New(SubCategory.BankFeesTemplateName, Description.Empty, category!, null);
            _ = context.Set<Category>().Add(category!);
            _ = context.Set<SubCategory>().Add(sub!);
        }

        if (!await context.Set<PaymentMethod>().AnyAsync(x => x.Kind == PaymentMethodKind.InvoicePayment))
        {
            var (_, template) = PaymentMethod.New(PaymentMethodId.New(), "payment_method_invoice_payment", Description.Empty,
                PaymentMethodKind.InvoicePayment, null);
            _ = context.Set<PaymentMethod>().Add(template!);
        }

        _ = await context.SaveChangesAsync();
    }

    private static DateTime On(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private static string Url(Budget b, string path = "") => $"v1/account/{b.AccountId}/financial-movement{path}";

    private static Task<HttpResponseMessage> PostAsync(Budget b, RegisterFinancialMovementInput input)
        => b.Owner.PostAsJsonAsync(Url(b), input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

    private static RegisterFinancialMovementInput Advance(Budget b, decimal value, decimal? fee = null, DateTime? date = null, string? card = null)
        => new()
        {
            Date = date ?? Today, Name = "SAQUE", Value = value, PaymentMethodId = Guid.Parse(card ?? b.Card), StatusId = 1,
            Type = "transfer", TransferKind = "card_cash_advance", Fee = fee is { } f ? new MovementFeeInput(f) : null,
        };

    private static RegisterFinancialMovementInput Expense(string name, string sub, string method, decimal value, DateTime? date = null)
        => new() { Date = date ?? Today, Name = name, Value = value, SubCategoryId = Guid.Parse(sub), PaymentMethodId = Guid.Parse(method), StatusId = 1 };

    private static async Task<FinancialMovementOutput> AddAsync(Budget b, RegisterFinancialMovementInput input)
        => await ReadAsync<FinancialMovementOutput>(await PostAsync(b, input));

    private static async Task<FinancialMovementOutput> GetAsync(Budget b, Guid id)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync(Url(b, $"/{id}"), TestContext.Current.CancellationToken));

    private static Task<HttpResponseMessage> PutAsync(Budget b, string id, RegisterFinancialMovementInput input)
        => b.Owner.PutAsJsonAsync(Url(b, $"/{id}"), input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

    [Fact]
    public async Task TheFee_IsNoRowOfItsOwn_MovesWithTheAdvance_AndCannotBeMovedByItself()
    {
        var b = await CreateAsync();
        var date = On(LastYear, 11, 4);
        var advance = await AddAsync(b, Advance(b, 500m, 21.84m, date));
        var feeId = Guid.Parse(advance.Transfer!.FeeMovementId!);
        var list = System.Text.Json.JsonDocument.Parse(await b.Owner.GetStringAsync(
            Url(b, $"?year={LastYear}&month=11"), TestContext.Current.CancellationToken)).RootElement.GetProperty("data");

        list.GetProperty("items").GetArrayLength().Should().Be(1);
        list.GetProperty("summary").GetProperty("month").GetProperty("count").GetInt32().Should().Be(1);

        var next = date.AddDays(10);
        (await PutAsync(b, advance.Id.ToString(), Advance(b, 500m, null, next))).EnsureSuccessStatusCode();
        var moved = await GetAsync(b, feeId);

        moved.Date.Date.Should().Be(next.Date);
        (moved.Invoice!.Year, moved.Invoice.Month).Should().Be((LastYear, 12));
        moved.Value.Should().Be(21.84m);

        var refused = await PutAsync(b, feeId.ToString(),
            Expense("TAXA", moved.SubCategory!.Id.ToString(), b.Card, 21.84m, date));

        refused.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        (await GetAsync(b, feeId)).Date.Date.Should().Be(next.Date);

        (await PutAsync(b, feeId.ToString(), Expense("TAXA", moved.SubCategory.Id.ToString(), b.Card, 25m, next))).EnsureSuccessStatusCode();
        (await GetAsync(b, feeId)).Value.Should().Be(25m);
    }

    private static async Task<(List<FinancialMovementOutput> Items, MovementsSummaryOutput Summary)> ListAsync(Budget b, string query = "",
        DateTime? month = null)
    {
        var at = month ?? Today;
        var body = await b.Owner.GetStringAsync(Url(b, $"?year={at.Year}&month={at.Month}&per_page=50{query}"), TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(body);
        var data = document.RootElement.GetProperty("data");
        var items = JsonSerializer.Deserialize<List<FinancialMovementOutput>>(data.GetProperty("items").GetRawText(), ComponentTestJson.Options)!;
        var summary = JsonSerializer.Deserialize<MovementsSummaryOutput>(data.GetProperty("summary").GetRawText(), ComponentTestJson.Options)!;
        return (items, summary);
    }

    private static async Task<DashboardOutput> DashboardAsync(Budget b, int year, int month)
        => await ReadAsync<DashboardOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/dashboard?year={year}&month={month}",
            TestContext.Current.CancellationToken));

    [Fact]
    public async Task EditingTheAdvance_AddsChangesAndRemovesItsFee()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500m));
        Task<HttpResponseMessage> Edit(decimal? fee) => b.Owner.PutAsJsonAsync(Url(b, $"/{advance.Id}"), new ModifyFinancialMovementInput
        {
            Date = advance.Date, Name = advance.Name, Value = 500m, PaymentMethodId = Guid.Parse(b.Card), Type = "transfer",
            TransferKind = "card_cash_advance", Fee = fee is { } value ? new MovementFeeInput(value) : null,
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        async Task<string?> FeeIdAsync() => (await GetAsync(b, advance.Id)).Transfer!.FeeMovementId;

        (await Edit(30m)).StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        var feeId = await FeeIdAsync();
        var added = await GetAsync(b, Guid.Parse(feeId!));
        await Edit(null);
        var kept = await FeeIdAsync();
        await Edit(12.5m);
        var changed = await GetAsync(b, Guid.Parse(feeId!));
        await Edit(0m);
        var removed = await FeeIdAsync();

        added.Value.Should().Be(30m);
        added.Date.Should().Be(advance.Date);
        added.Invoice.Should().Be((await GetAsync(b, advance.Id)).Invoice);
        kept.Should().Be(feeId);
        changed.Value.Should().Be(12.5m);
        removed.Should().BeNull();
    }

    /// <summary>500 advanced on the first day of last year, given back in 5 × 120: 100 of fees in the end.</summary>
    [Fact]
    public async Task AnAdvanceInInstallments_EntersTheBalanceOnce_AndOnlyWhatIsAboveItCounts()
    {
        var b = await CreateAsync();
        var plan = Enumerable.Range(1, 5).Select(n => new MovementInstallmentRowInput(n, On(LastYear, n, 10), 120m)).ToList();

        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(5, plan) });
        var (january, summary) = await ListAsync(b, month: On(LastYear, 1, 1));
        var installment = january.Single(m => m.Id != advance.Id);
        var dashboard = await DashboardAsync(b, LastYear, 1);

        advance.Invoice.Should().BeNull();
        advance.Transfer!.RepaidInInstallments.Should().BeTrue();
        advance.Transfer.FeeMovementId.Should().BeNull();
        installment.Value.Should().Be(120m);
        installment.AdvanceRepayment!.Should().Be(new MovementAdvanceRepaymentOutput(advance.Id.ToString(), 100m));
        installment.Transfer.Should().BeNull();
        installment.Invoice!.Month.Should().Be(1);
        summary.Month.Expenses.Should().Be(20m);
        summary.Month.Transfers!.Total.Should().Be(500m);
        dashboard.Spending!.Month.Should().Be(20m);
        dashboard.Spending.OnCard.Should().Be(20m);
    }

    [Fact]
    public async Task AnAdvanceInInstallments_RefusesAnAmountItsInstallmentsDoNotGiveBack_AndDeletingItTakesTheInstallments()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(5) });

        var changed = await PutAsync(b, advance.Id.ToString(), Advance(b, 600m, date: On(LastYear, 1, 5)));
        var deleted = await b.Owner.DeleteAsync(Url(b, $"/{advance.Id}"), TestContext.Current.CancellationToken);
        var (march, _) = await ListAsync(b, month: On(LastYear, 3, 1));

        changed.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        deleted.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        march.Should().BeEmpty();
    }

    [Fact]
    public async Task TheAmountOfTheAdvance_CanChange_WithTheInstallmentsSharedOutAgain()
    {
        var b = await CreateAsync();
        var plan = Enumerable.Range(1, 5).Select(n => new MovementInstallmentRowInput(n, On(LastYear, n, 10), 120m)).ToList();
        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(5, plan) });
        // 600 advanced, the same 20% in fees: 5 × 144
        var bigger = plan.Select(r => r with { Value = 144m }).ToList();

        var response = await EditAsync(b, advance.Id, EditOfAdvance(b, advance, bigger) with { Value = 600m });
        var after = await InstallmentsAsync(b, advance.Id);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        (await GetAsync(b, advance.Id)).Value.Should().Be(600m);
        after.Select(r => r.Value).Should().AllBeEquivalentTo(144m);
        after.Sum(r => r.Principal).Should().Be(600m);
        after.Select(r => r.Principal).Should().AllBeEquivalentTo(120m);
    }

    [Fact]
    public async Task TheAmountOfTheAdvance_CanDropWithoutAPlan_WhileTheInstallmentsStillGiveItBack()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(5) });

        var response = await EditAsync(b, advance.Id, EditOfAdvance(b, advance) with { Value = 400m });
        var after = await InstallmentsAsync(b, advance.Id);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        (await GetAsync(b, advance.Id)).Value.Should().Be(400m);
        after.Select(r => r.Value).Should().AllBeEquivalentTo(100m);
        after.Select(r => r.Principal).Should().AllBeEquivalentTo(80m);
    }

    [Fact]
    public async Task ANewAmountOfTheAdvance_ThatThePlanDoesNotGiveBack_IsRefused()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(5) });
        var rows = (await InstallmentsAsync(b, advance.Id)).Select(r => new MovementInstallmentRowInput(r.Number, r.Date, 110m)).ToList();

        var response = await EditAsync(b, advance.Id, EditOfAdvance(b, advance, rows) with { Value = 600m });

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        (await GetAsync(b, advance.Id)).Value.Should().Be(500m);
        (await InstallmentsAsync(b, advance.Id)).Select(r => r.Value).Should().AllBeEquivalentTo(100m);
    }

    [Fact]
    public async Task AnAdvanceAlreadyRecorded_CanBeRepaidInInstallmentsOnEdit()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)));
        var edit = new ModifyFinancialMovementInput
        {
            Date = advance.Date, Name = advance.Name, Value = 500m, PaymentMethodId = Guid.Parse(b.Card), StatusId = 1,
            Type = "transfer", TransferKind = "card_cash_advance", Installments = new MovementInstallmentsInput(5),
        };

        var response = await b.Owner.PutAsJsonAsync(Url(b, $"/{advance.Id}"), edit, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var after = await GetAsync(b, advance.Id);
        var (march, _) = await ListAsync(b, month: On(LastYear, 3, 1));
        var again = await b.Owner.PutAsJsonAsync(Url(b, $"/{advance.Id}"), edit, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        after.Transfer!.RepaidInInstallments.Should().BeTrue();
        after.Invoice.Should().BeNull();
        march.Single().AdvanceRepayment!.AdvanceId.Should().Be(advance.Id.ToString());
        again.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
    }

    private static async Task<List<InstallmentSeriesRowOutput>> InstallmentsAsync(Budget b, Guid id)
        => await ReadAsync<List<InstallmentSeriesRowOutput>>(
            await b.Owner.GetAsync(Url(b, $"/{id}/installments"), TestContext.Current.CancellationToken));

    private static ModifyFinancialMovementInput EditOfAdvance(Budget b, FinancialMovementOutput advance,
        List<MovementInstallmentRowInput>? plan = null, string? name = null)
        => new()
        {
            Date = advance.Date, Name = name ?? advance.Name, Value = advance.Value, PaymentMethodId = Guid.Parse(b.Card), StatusId = 1,
            Type = "transfer", TransferKind = "card_cash_advance", Plan = plan,
        };

    private static Task<HttpResponseMessage> EditAsync(Budget b, Guid id, ModifyFinancialMovementInput input)
        => b.Owner.PutAsJsonAsync(Url(b, $"/{id}"), input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

    [Fact]
    public async Task TheAdvance_ListsItsInstallments_AndEditsThemFromItself()
    {
        var b = await CreateAsync();
        var plan = Enumerable.Range(1, 5).Select(n => new MovementInstallmentRowInput(n, On(LastYear, n, 10), 120m)).ToList();
        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(5, plan) });

        var listed = await InstallmentsAsync(b, advance.Id);
        var changed = plan.Select(r => r.Number switch
        {
            1 => r with { Invoice = new MovementInvoiceInput(LastYear, 2) },
            5 => r with { Value = 620m },
            _ => r,
        }).ToList();
        var response = await EditAsync(b, advance.Id, EditOfAdvance(b, advance, changed, "SAQUE REVOLUT"));
        var after = await InstallmentsAsync(b, advance.Id);
        var renamed = await GetAsync(b, Guid.Parse(after[1].Id));

        listed.Select(r => r.Number).Should().Equal(1, 2, 3, 4, 5);
        listed.Select(r => r.Principal).Should().AllBeEquivalentTo(100m);
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        after[0].Invoice!.Month.Should().Be(2);
        after[4].Value.Should().Be(620m);
        after.Sum(r => r.Principal).Should().Be(500m);
        after[4].Principal.Should().BeGreaterThan(after[0].Principal!.Value);
        renamed.Name.Should().Be("SAQUE REVOLUT");
    }

    [Fact]
    public async Task APlanOfTheAdvance_ThatGivesBackLessThanIt_IsRefused()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(5) });
        var rows = (await InstallmentsAsync(b, advance.Id))
            .Select(r => new MovementInstallmentRowInput(r.Number, r.Date, r.Number == 5 ? 50m : r.Value)).ToList();

        var response = await EditAsync(b, advance.Id, EditOfAdvance(b, advance, rows));

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        (await InstallmentsAsync(b, advance.Id))[4].Value.Should().Be(100m);
    }

    [Fact]
    public async Task InstallmentsThatGiveBackLessThanTheAdvance_AreRefused()
    {
        var b = await CreateAsync();
        var plan = Enumerable.Range(1, 2).Select(n => new MovementInstallmentRowInput(n, On(LastYear, n, 10), 200m)).ToList();

        var response = await PostAsync(b, Advance(b, 500m, date: On(LastYear, 1, 5)) with { Installments = new MovementInstallmentsInput(2, plan) });

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        (await ListAsync(b, month: On(LastYear, 1, 1))).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_WithAFee_CreatesTheAdvanceAndItsFee_LinkedBothWays()
    {
        var b = await CreateAsync();

        var advance = await AddAsync(b, Advance(b, 500, fee: 12.50m));

        advance.Kind.Should().Be("transfer");
        advance.Type.Name.Should().Be("transfer");
        advance.StatusCode.Should().Be("realized");
        advance.Category.Should().BeNull();
        advance.SubCategory.Should().BeNull();
        advance.Invoice.Should().NotBeNull("a cash advance lands on the card invoice");
        advance.FeeId.Should().NotBeNull();
        advance.Transfer.Should().BeEquivalentTo(new MovementTransferOutput("card_cash_advance", advance.FeeId.ToString(), null));

        var fee = await GetAsync(b, advance.FeeId!.Value);
        fee.Kind.Should().Be("expense");
        fee.Name.Should().Be("Taxa do saque");
        fee.Value.Should().Be(12.50m);
        fee.PaymentMethod.Id.Should().Be(b.Card);
        fee.Invoice.Should().Be(advance.Invoice);
        fee.SubCategory.Should().NotBeNull();
        fee.Transfer.Should().BeEquivalentTo(new MovementTransferOutput("card_cash_advance", null, advance.Id.ToString()));
        fee.FeeId.Should().BeNull("only the POST of an advance answers with the id of its fee");
    }

    [Fact]
    public async Task Post_WithoutAFee_HasNoFee_AndTheFeeNameFollowsTheLanguage()
    {
        var b = await CreateAsync();

        var advance = await AddAsync(b, Advance(b, 300));

        advance.FeeId.Should().BeNull();
        advance.Transfer.Should().BeEquivalentTo(new MovementTransferOutput("card_cash_advance", null, null));

        using var request = new HttpRequestMessage(HttpMethod.Post, Url(b)) { Content = JsonContent.Create(Advance(b, 100, fee: 5), options: ComponentTestJson.Options) };
        request.Headers.AcceptLanguage.ParseAdd("en-US");
        var english = await ReadAsync<FinancialMovementOutput>(await b.Owner.SendAsync(request, TestContext.Current.CancellationToken));
        (await GetAsync(b, english.FeeId!.Value)).Name.Should().Be("Cash advance fee");
    }

    [Fact]
    public async Task Refusals()
    {
        var b = await CreateAsync();
        var expense = await AddAsync(b, Expense("FEIRA", b.Market, b.Debit, 40));
        var advance = await AddAsync(b, Advance(b, 200, fee: 4));

        (await ErrorAsync(await PostAsync(b, Advance(b, 100, card: b.Debit)))).Code.Should().Be(16_074);
        (await ErrorAsync(await PostAsync(b, Advance(b, 100, date: Today.AddDays(2))))).Code.Should().Be(16_076);
        (await ErrorAsync(await PostAsync(b, Advance(b, 100) with { SubCategoryId = Guid.Parse(b.Market) })))
            .Code.Should().Be(16_075);
        (await ErrorAsync(await PostAsync(b, Advance(b, 100) with { TransferKind = null }))).Code.Should().Be(16_075);
        (await ErrorAsync(await PostAsync(b, Advance(b, 100, fee: 0)))).Code.Should().Be(16_078);
        (await ErrorAsync(await PostAsync(b, Expense("FEIRA", b.Market, b.Debit, 40) with { Fee = new MovementFeeInput(2) })))
            .Code.Should().Be(16_078);

        // a fee for something that is not an advance, or for an advance that already has its fee
        (await ErrorAsync(await PostAsync(b, Expense("TAXA", b.Market, b.Card, 3) with { ParentMovementId = expense.Id })))
            .Code.Should().Be(16_107);
        (await ErrorAsync(await PostAsync(b, Expense("TAXA", b.Market, b.Card, 3) with { ParentMovementId = advance.Id })))
            .Code.Should().Be(16_107);
        (await PostAsync(b, Expense("TAXA", b.Market, b.Card, 0) with { ParentMovementId = advance.Id })).IsSuccessStatusCode.Should().BeFalse();

        // a category is of income or expense, never of transfer
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/category", new CreateCategoryInput { Name = "Saques", TypeId = MovementType.Transfer.Key },
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(System.Net.HttpStatusCode.UnprocessableEntity);

        // the type never changes on an edit, either way
        var toExpense = await b.Owner.PutAsJsonAsync(Url(b, $"/{advance.Id}"), new ModifyFinancialMovementInput
        {
            Date = Today, Name = "SAQUE", Value = 200, PaymentMethodId = Guid.Parse(b.Card), StatusId = 1, SubCategoryId = Guid.Parse(b.Market),
            Type = "expense",
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        (await ErrorAsync(toExpense)).Code.Should().Be(16_077);
        var toTransfer = await b.Owner.PutAsJsonAsync(Url(b, $"/{expense.Id}"), new ModifyFinancialMovementInput
        {
            Date = Today, Name = "FEIRA", Value = 40, PaymentMethodId = Guid.Parse(b.Card), StatusId = 1, Type = "transfer",
            TransferKind = "card_cash_advance",
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        (await ErrorAsync(toTransfer)).Code.Should().Be(16_077);

        // without the "bank-fees" template linked, an advance goes alone but not with a fee
        var bare = await CreateAsync(seedBankFees: false);
        (await ErrorAsync(await PostAsync(bare, Advance(bare, 100, fee: 3)))).Code.Should().Be(16_079);
        (await PostAsync(bare, Advance(bare, 100))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Put_ChangesTheEditableFields_AndKeepsTheType()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 200));

        var edited = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(Url(b, $"/{advance.Id}"), new ModifyFinancialMovementInput
        {
            Date = Today.AddDays(-1), Name = "SAQUE ATM", Description = "aeroporto", Value = 250, PaymentMethodId = Guid.Parse(b.Card), StatusId = 1,
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken));

        edited.Kind.Should().Be("transfer");
        edited.Value.Should().Be(250);
        edited.Name.Should().Be("SAQUE ATM");
        edited.Transfer!.Kind.Should().Be("card_cash_advance");
    }

    [Fact]
    public async Task List_FiltersByType_AndTheSummaryKeepsTransfersApart()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, Expense("SALARIO", b.Salary, b.Debit, 1000));
        _ = await AddAsync(b, Expense("FEIRA", b.Market, b.Debit, 40));
        _ = await AddAsync(b, Expense("MERCADO", b.Market, b.Card, 60));
        var advance = await AddAsync(b, Advance(b, 500, fee: 10));

        var (items, summary) = await ListAsync(b);

        items.Should().HaveCount(4, "the fee is inside the row of its advance");
        summary.Month.Transfers.Should().Be(new MovementsTransfersTotal(1, 500));
        summary.Month.Expenses.Should().Be(40 + 60 + 10, "the advance is not an expense, its fee is");
        summary.Month.Income.Should().Be(1000);
        summary.Filtered.Invoice.Should().Be(60 + 500 + 10, "the advance lands on the card invoice");
        summary.Filtered.Balance.Should().Be(1000 - 40 + 500, "the advance enters the balance, card purchases do not");

        (await ListAsync(b, "&type=transfer")).Items.Should().ContainSingle().Which.Id.Should().Be(advance.Id);
        (await ListAsync(b, "&type=expense")).Items.Select(x => x.Name).Should().BeEquivalentTo(["FEIRA", "MERCADO", "Taxa do saque"]);
        (await ListAsync(b, "&type=income")).Items.Should().ContainSingle(x => x.Name == "SALARIO");
        (await ListAsync(b, "&payment=card")).Items.Select(x => x.Name).Should().BeEquivalentTo(["MERCADO", "SAQUE"]);
        (await ListAsync(b, "&payment=account")).Items.Select(x => x.Name).Should().BeEquivalentTo(["SALARIO", "FEIRA"]);

        var listed = items.Single(x => x.Id == advance.Id);
        listed.Transfer!.FeeMovementId.Should().Be(advance.FeeId.ToString());
        (await GetAsync(b, advance.FeeId!.Value)).Transfer!.ParentId.Should().Be(advance.Id.ToString());
    }

    [Fact]
    public async Task DeleteAndRestore_CascadeToTheFee_TheFeeAloneCanGo_AndBeLaunchedAgain()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500, fee: 10));
        var feeId = advance.FeeId!.Value;

        (await b.Owner.DeleteAsync(Url(b, $"/{advance.Id}"), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await ListAsync(b)).Items.Should().BeEmpty();
        (await ListAsync(b, "&audit=deleted")).Items.Should().ContainSingle().Which.Id.Should().Be(advance.Id);
        (await GetAsync(b, feeId)).DeletedAt.Should().NotBeNull();

        // the fee does not come back alone while its advance is in the trash
        (await b.Owner.PostAsync(Url(b, $"/{feeId}/restore"), null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeFalse();

        (await b.Owner.PostAsync(Url(b, $"/{advance.Id}/restore"), null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await ListAsync(b)).Items.Should().ContainSingle().Which.Id.Should().Be(advance.Id);
        (await GetAsync(b, feeId)).DeletedAt.Should().BeNull();

        // only the fee
        (await b.Owner.DeleteAsync(Url(b, $"/{feeId}"), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var alone = await GetAsync(b, advance.Id);
        alone.DeletedAt.Should().BeNull();
        alone.Transfer!.FeeMovementId.Should().BeNull();

        // "Lançar taxa": a new fee for the advance
        var oldFee = await GetAsync(b, feeId);
        var launched = await AddAsync(b, Expense("TAXA", oldFee.SubCategory!.Id, b.Card, 7) with { ParentMovementId = advance.Id });
        launched.Transfer!.ParentId.Should().Be(advance.Id.ToString());
        (await GetAsync(b, advance.Id)).Transfer!.FeeMovementId.Should().Be(launched.Id.ToString());
    }

    [Fact]
    public async Task Dashboard_BalanceRisesWithTheAdvance_InvoiceHasIt_AndPayingTheInvoiceBringsItBack()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, Expense("SALARIO", b.Salary, b.Debit, 1000, On(LastYear, 3, 1)));
        _ = await AddAsync(b, Expense("PINGO DOCE", b.Market, b.Debit, 30, On(LastYear, 3, 8)));
        _ = await AddAsync(b, Expense("CONTINENTE", b.Market, b.Card, 100, On(LastYear, 3, 5)));
        var before = await DashboardAsync(b, LastYear, 3);

        var advance = await AddAsync(b, Advance(b, 500, fee: 10, date: On(LastYear, 3, 6)));
        var d = await DashboardAsync(b, LastYear, 3);

        d.Balance!.Current.Should().Be(before.Balance!.Current + 500, "the cash enters the balance; the fee goes through the invoice");
        d.Spending!.Month.Should().Be(before.Spending!.Month + 10, "only the fee is spending");
        d.Spending.OnCard.Should().Be(before.Spending.OnCard + 10);
        d.Spending.AccountOutflows.Should().Be(before.Spending.AccountOutflows);
        d.Kpis!.MonthlyResult.Should().Be(before.Kpis!.MonthlyResult);
        var march = d.Cards.Single(c => c.CardId == b.Card).Invoices.Single(i => i.Month == 3);
        march.Total.Should().Be(610);
        march.Purchases.Single(p => p.MovementId == advance.Id.ToString()).Kind.Should().Be("cash_advance");
        march.Purchases.Single(p => p.MovementId == advance.FeeId.ToString()).Kind.Should().BeNull();

        var invoicePayment = await InvoicePaymentMethodAsync(b);
        var payment = await AddAsync(b, new RegisterFinancialMovementInput
        {
            Date = On(LastYear, 3, 20), Name = "PAGAMENTO FATURA", Value = 610, PaymentMethodId = invoicePayment, StatusId = 1,
            InvoiceCardId = Guid.Parse(b.Card), Invoice = new MovementInvoiceInput(LastYear, 3),
        });

        (await DashboardAsync(b, LastYear, 3)).Balance!.Current.Should().Be(1000 - 30 - 100 - 10, "the advance left with the invoice");

        var purchases = await ReadAsync<List<InvoicePurchaseOutput>>(await b.Owner.GetAsync(Url(b, $"/{payment.Id}/invoice-purchases"),
            TestContext.Current.CancellationToken));
        purchases.Should().HaveCount(3);
        var cash = purchases.Single(p => p.Id == advance.Id.ToString());
        cash.Kind.Should().Be("cash_advance");
        cash.Category.Should().BeNull();
        purchases.Single(p => p.Id == advance.FeeId.ToString()).Kind.Should().Be("purchase");
        (await ListAsync(b, $"&card={b.Card}&invoice={LastYear}-03", On(LastYear, 3, 1))).Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task OpenInvoiceUsed_IncludesTheAdvance()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, Expense("MERCADO", b.Market, b.Card, 60));
        _ = await AddAsync(b, Advance(b, 500, fee: 10));

        var methods = await ListAsync<PaymentMethodOutput>(b.Owner, $"v1/account/{b.AccountId}/payment-method");

        methods.Single(x => x.Id == b.Card).OpenInvoice!.Used.Should().Be(570);
    }

    [Fact]
    public async Task ReportsAndDashboardSpending_IgnoreTheAdvance()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, Expense("SALARIO", b.Salary, b.Debit, 1000));
        _ = await AddAsync(b, Expense("FEIRA", b.Market, b.Card, 40));
        var reports = new[]
        {
            $"v1/account/{b.AccountId}/category-summary?year={Today.Year}&month={Today.Month}",
            $"v1/account/{b.AccountId}/financial-summary?year={Today.Year}&month={Today.Month}",
            $"v1/account/{b.AccountId}/budget/{Today.Year}/vs-actual",
        };

        async Task<List<string>> SnapshotAsync()
        {
            var bodies = new List<string>();
            foreach (var report in reports)
            {
                // the data only: the trace id changes on every call
                using var document = JsonDocument.Parse(await b.Owner.GetStringAsync(report, TestContext.Current.CancellationToken));
                bodies.Add(document.RootElement.GetProperty("data").GetRawText());
            }

            var d = await DashboardAsync(b, Today.Year, Today.Month);
            bodies.Add(JsonSerializer.Serialize(new { d.Spending, d.ByCategory, d.Weekly, d.Kpis!.MonthlyResult }, ComponentTestJson.Options));
            return bodies;
        }

        var before = await SnapshotAsync();
        _ = await AddAsync(b, Advance(b, 500));
        var after = await SnapshotAsync();

        after.Should().Equal(before, "a transfer is neither income nor expense");

        _ = await AddAsync(b, Advance(b, 100, fee: 3));
        var withFee = await SnapshotAsync();
        withFee[0].Should().NotBe(before[0], "the fee is an expense");
    }

    [Fact]
    public async Task History_NamesTheCard()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, Advance(b, 500, fee: 10));

        async Task<AccountHistoryOutput> HistoryAsync(string lang)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"v1/account/{b.AccountId}/history?take=50");
            request.Headers.AcceptLanguage.ParseAdd(lang);
            return await ReadAsync<AccountHistoryOutput>(await b.Owner.SendAsync(request, TestContext.Current.CancellationToken));
        }

        var texts = (await HistoryAsync("pt-BR")).Items.Select(i => i.Text).ToList();
        texts.Should().Contain("lançou um saque no cartão Nubank (R$ 500,00)");
        texts.Should().Contain(t => t.StartsWith("lançou o movimento \"Taxa do saque\"", StringComparison.Ordinal));
        (await HistoryAsync("en")).Items.Select(i => i.Text).Should().Contain(t => t.StartsWith("added a cash advance on the card Nubank", StringComparison.Ordinal));
        (await HistoryAsync("es")).Items.Select(i => i.Text).Should().Contain(t => t.StartsWith("registró un retiro de efectivo con la tarjeta Nubank", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PlanLimit_CountsTheAdvanceAndItsFee()
    {
        await _factory.PublishPlansAsync(2, BudgetVsActualTests.Unlimited() with
        {
            Limits = new Dictionary<string, long?>(BudgetVsActualTests.Unlimited().Limits) { [Limits.MonthlyTransactionsMax] = 2 },
        });
        var b = await CreateAsync();
        _ = await AddAsync(b, Expense("FEIRA", b.Market, b.Debit, 40));

        (await ErrorAsync(await PostAsync(b, Advance(b, 100, fee: 3)))).Code.Should().Be(16_004,
            "the advance and its fee are two movements");
        (await PostAsync(b, Advance(b, 100))).EnsureSuccessStatusCode();
        (await ListAsync(b)).Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Purge_TakesTheFeeWithItsAdvance()
    {
        var b = await CreateAsync();
        var advance = await AddAsync(b, Advance(b, 500, fee: 10));
        (await b.Owner.DeleteAsync(Url(b, $"/{advance.Id}"), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var scopes = _factory.Services.GetRequiredService<IServiceScopeFactory>();
        using (var scope = scopes.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            var row = await context.Set<FinancialMovement>().IgnoreQueryFilters()
                .SingleAsync(x => x.Name == "SAQUE", TestContext.Current.CancellationToken);
            context.Entry(row).Property(x => x.DeletedAt).CurrentValue = DateTime.UtcNow.AddDays(-31);
            _ = await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var job = new FinancialMovementPurgeJob(scopes, _factory.Services.GetRequiredService<IAttachmentStorage>(),
            NullLogger<FinancialMovementPurgeJob>.Instance);

        (await job.PurgeAsync(DateTime.UtcNow, CancellationToken.None)).Should().Be(2);
        (await ListAsync(b, "&audit=deleted")).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Export_PutsTransfersInTheirOwnSheet()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, Expense("FEIRA", b.Market, b.Debit, 40));
        _ = await AddAsync(b, Advance(b, 500, fee: 10));

        var export = await ReadAsync<AccountExportOutput>(await b.Owner.PostAsync($"v1/account/{b.AccountId}/export", null,
            TestContext.Current.CancellationToken));
        var file = await b.Owner.GetAsync(export.Url!.Replace("/accounts/", string.Empty), TestContext.Current.CancellationToken);
        using var book = new XLWorkbook(await file.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));

        book.Worksheet(1).Column(2).CellsUsed().Select(c => c.GetString()).Should().Contain(["FEIRA", "Taxa do saque"]).And.NotContain("SAQUE");
        var transfers = book.Worksheet("Transferências");
        transfers.Column(2).CellsUsed().Select(c => c.GetString()).Should().Equal("Nome", "SAQUE");
        transfers.Cell(2, 5).GetString().Should().Be("Nubank");
    }

    [Fact]
    public async Task ThePaidInvoicesOfACard_AreTheOnesWithARealizedPayment()
    {
        var b = await CreateAsync();
        var invoicePayment = await InvoicePaymentMethodAsync(b);
        (await PostAsync(b, new RegisterFinancialMovementInput
        {
            Date = On(LastYear, 3, 20), Name = "PAGAMENTO FATURA", Value = 100, PaymentMethodId = invoicePayment, StatusId = 1,
            InvoiceCardId = Guid.Parse(b.Card), Invoice = new MovementInvoiceInput(LastYear, 3),
        })).EnsureSuccessStatusCode();

        var paid = await ReadAsync<List<MovementInvoiceOutput>>(await b.Owner.GetAsync(Url(b, $"/paid-invoices?cardId={b.Card}"),
            TestContext.Current.CancellationToken));

        paid.Should().ContainSingle().Which.Should().Be(new MovementInvoiceOutput(b.Card, LastYear, 3));
    }

    private async Task<Guid> InvoicePaymentMethodAsync(Budget b)
    {
        var methods = await ListAsync<PaymentMethodOutput>(b.Owner, $"v1/account/{b.AccountId}/payment-method");
        return Guid.Parse(methods.Single(x => x.Kind == 9).Id);
    }
}
