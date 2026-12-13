using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>A credit on a card invoice lowers the invoice, never the balance, and is income or less spending.</summary>
public sealed class CardCreditEndpointsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Today = DateTime.UtcNow.Date.AddHours(12);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, Guid Groceries, Guid Debit, Guid Card)
    {
        public string Movements => $"v1/account/{AccountId}/financial-movement";

        public RegisterFinancialMovementInput Purchase(decimal value = 200m) => new()
        {
            Date = Today, Name = "MERCADO", Value = value, PaymentMethodId = Card, StatusId = 1, SubCategoryId = Groceries,
        };

        public RegisterFinancialMovementInput Credit(decimal value = 50m, string kind = "refund", Guid? original = null) => new()
        {
            Date = Today, Name = "ESTORNO", Value = value, PaymentMethodId = Card, StatusId = 1, SubCategoryId = Groceries,
            CardCredit = new(kind, original),
        };
    }

    private sealed record Month(List<FinancialMovementOutput> Items, MovementsSummaryOutput Summary);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var food = await CreateCategoryAsync(owner, accountId, "Casa");
        var groceries = await CreateSubCategoryAsync(owner, accountId, food.Id, "Mercado");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var card = await CreatePaymentMethodAsync(owner, accountId,
            new CreatePaymentMethodInput { Name = "Cartão", Kind = 3, ClosingDay = 18, DueDay = 25 });
        return new Budget(accountId, owner, Guid.Parse(groceries.Id), Guid.Parse(debit.Id), Guid.Parse(card.Id));
    }

    private static async Task<FinancialMovementOutput> PostAsync(Budget b, RegisterFinancialMovementInput input)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(b.Movements, input, ComponentTestJson.Options, Ct));

    private static async Task<HttpStatusCode> StatusOfPostAsync(Budget b, RegisterFinancialMovementInput input)
        => (await b.Owner.PostAsJsonAsync(b.Movements, input, ComponentTestJson.Options, Ct)).StatusCode;

    private static async Task<Month> MonthAsync(Budget b)
    {
        var body = await b.Owner.GetStringAsync($"{b.Movements}?year={Today.Year}&month={Today.Month}&perPage=50", Ct);
        var data = JsonDocument.Parse(body).RootElement.GetProperty("data");
        return new Month(
            JsonSerializer.Deserialize<List<FinancialMovementOutput>>(data.GetProperty("items").GetRawText(), ComponentTestJson.Options)!,
            JsonSerializer.Deserialize<MovementsSummaryOutput>(data.GetProperty("summary").GetRawText(), ComponentTestJson.Options)!);
    }

    [Fact]
    public async Task ARefund_LowersTheSpendingAndTheInvoice_AndNotTheBalance()
    {
        var b = await CreateAsync();
        var purchase = await PostAsync(b, b.Purchase());

        var credit = await PostAsync(b, b.Credit(original: purchase.Id));
        var month = await MonthAsync(b);

        credit.CardCredit!.Kind.Should().Be("refund");
        credit.CardCredit.OffsetsExpense.Should().BeTrue();
        credit.CardCredit.OriginalPurchaseId.Should().Be(purchase.Id.ToString());
        credit.Invoice.Should().Be(purchase.Invoice);
        month.Summary.Month.Expenses.Should().Be(150m);
        month.Summary.Month.Income.Should().Be(0);
        month.Summary.Filtered.Invoice.Should().Be(150m);
        month.Summary.Filtered.Balance.Should().Be(0);
    }

    [Fact]
    public async Task ACashbackWithAnIncomeCategory_IsIncome()
    {
        var b = await CreateAsync();
        var earnings = await CreateCategoryAsync(b.Owner, b.AccountId, "Ganhos", Andor.Accounts.Domain.MovementTypes.MovementType.MoneyDeposit);
        var rewards = await CreateSubCategoryAsync(b.Owner, b.AccountId, earnings.Id, "Prémios");

        var credit = await PostAsync(b, b.Credit(kind: "cashback") with { SubCategoryId = Guid.Parse(rewards.Id) });
        var month = await MonthAsync(b);

        credit.CardCredit!.OffsetsExpense.Should().BeFalse();
        month.Summary.Month.Income.Should().Be(50m);
        month.Summary.Month.Expenses.Should().Be(0);
        month.Summary.Filtered.Invoice.Should().Be(-50m);
        month.Summary.Filtered.Balance.Should().Be(0);
    }

    [Fact]
    public async Task ACardCredit_NeedsACardAndAPurchaseOfTheAccount()
    {
        var b = await CreateAsync();

        (await StatusOfPostAsync(b, b.Credit() with { PaymentMethodId = b.Debit })).Should().Be(HttpStatusCode.BadRequest);
        (await StatusOfPostAsync(b, b.Credit(kind: "gift"))).Should().Be(HttpStatusCode.BadRequest);
        (await StatusOfPostAsync(b, b.Credit(original: Guid.NewGuid()))).Should().Be(HttpStatusCode.BadRequest);
        (await StatusOfPostAsync(b, b.Credit() with { RepeatMonthly = true })).Should().Be(HttpStatusCode.BadRequest);
        (await MonthAsync(b)).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ACashbackSentToTheInvoice_IsACreditOnTheCard()
    {
        var b = await CreateAsync();
        var input = b.Purchase() with { Discount = new(20m, "cashback", DateOnly.FromDateTime(Today), "invoice") };

        var purchase = await PostAsync(b, input);
        var month = await MonthAsync(b);

        purchase.Discount!.Destination.Should().Be("invoice");
        var credit = month.Items.Should().ContainSingle(x => x.CashbackOf == purchase.Id.ToString()).Which;
        credit.PaymentMethod.Id.Should().Be(b.Card.ToString());
        month.Summary.Month.Expenses.Should().Be(180m);
        month.Summary.Filtered.Invoice.Should().Be(180m);
        month.Summary.Filtered.Balance.Should().Be(0);
    }

    [Fact]
    public async Task TheDashboard_ShowsTheCreditInTheInvoice()
    {
        var b = await CreateAsync();
        var purchase = await PostAsync(b, b.Purchase());
        await PostAsync(b, b.Credit());

        var body = await b.Owner.GetStringAsync($"v1/account/{b.AccountId}/dashboard?year={Today.Year}&month={Today.Month}", Ct);
        var data = JsonDocument.Parse(body).RootElement.GetProperty("data");

        var invoice = data.GetProperty("cards")[0].GetProperty("invoices").EnumerateArray()
            .Single(x => x.GetProperty("month").GetInt32() == purchase.Invoice!.Month);
        invoice.GetProperty("total").GetDecimal().Should().Be(150m);
        invoice.GetProperty("purchases").EnumerateArray().Select(x => x.GetProperty("amount").GetDecimal()).Should().BeEquivalentTo([200m, -50m]);
        data.GetProperty("spending").GetProperty("month").GetDecimal().Should().Be(150m);
    }

    [Fact]
    public async Task EditingACredit_KeepsItOne_AndAPurchaseNeverBecomesOne()
    {
        var b = await CreateAsync();
        var purchase = await PostAsync(b, b.Purchase());
        var credit = await PostAsync(b, b.Credit());
        var edit = new ModifyFinancialMovementInput
        {
            Date = Today, Name = "ESTORNO", Value = 30m, PaymentMethodId = b.Card, StatusId = 1, SubCategoryId = b.Groceries,
        };

        var edited = await ReadAsync<FinancialMovementOutput>(
            await b.Owner.PutAsJsonAsync($"{b.Movements}/{credit.Id}", edit, ComponentTestJson.Options, Ct));
        var refused = await b.Owner.PutAsJsonAsync($"{b.Movements}/{purchase.Id}", edit with { CardCredit = new("refund") },
            ComponentTestJson.Options, Ct);

        edited.CardCredit!.Kind.Should().Be("refund");
        edited.Value.Should().Be(30m);
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MonthAsync(b)).Summary.Month.Expenses.Should().Be(170m);
    }

    [Fact]
    public async Task OnlyACardCashback_GoesToTheInvoice()
    {
        var b = await CreateAsync();
        var input = b.Purchase() with { PaymentMethodId = b.Debit, Discount = new(20m, "cashback", DateOnly.FromDateTime(Today), "invoice") };

        (await StatusOfPostAsync(b, input)).Should().Be(HttpStatusCode.BadRequest);
    }
}
