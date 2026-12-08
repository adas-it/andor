using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>A cashback is money that arrives later: it lowers the spending and enters the balance, but is not income.</summary>
public sealed class MovementCashbackEndpointsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Today = DateTime.UtcNow.Date.AddHours(12);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, Guid Financing, Guid Debit, Guid Card)
    {
        public string Movements => $"v1/account/{AccountId}/financial-movement";

        public RegisterFinancialMovementInput Payment(DateOnly arrives, Guid? method = null) => new()
        {
            Date = Today, Name = "FINANCIAMENTO", Value = 524m, PaymentMethodId = method ?? Debit, StatusId = 1,
            SubCategoryId = Financing, Discount = new(80m, "cashback", arrives),
        };
    }

    private sealed record Month(List<FinancialMovementOutput> Items, MovementsSummaryOutput Summary);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var debts = await CreateCategoryAsync(owner, accountId, "Dívidas");
        var financing = await CreateSubCategoryAsync(owner, accountId, debts.Id, "Financiamento");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var card = await CreatePaymentMethodAsync(owner, accountId,
            new CreatePaymentMethodInput { Name = "Cartão", Kind = 3, ClosingDay = 18, DueDay = 25 });
        return new Budget(accountId, owner, Guid.Parse(financing.Id), Guid.Parse(debit.Id), Guid.Parse(card.Id));
    }

    private static async Task<FinancialMovementOutput> PostAsync(Budget b, RegisterFinancialMovementInput input)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(b.Movements, input, ComponentTestJson.Options, Ct));

    private static async Task<Month> MonthAsync(Budget b, DateTime month)
    {
        var body = await b.Owner.GetStringAsync($"{b.Movements}?year={month.Year}&month={month.Month}&perPage=50", Ct);
        var data = JsonDocument.Parse(body).RootElement.GetProperty("data");
        return new Month(
            JsonSerializer.Deserialize<List<FinancialMovementOutput>>(data.GetProperty("items").GetRawText(), ComponentTestJson.Options)!,
            JsonSerializer.Deserialize<MovementsSummaryOutput>(data.GetProperty("summary").GetRawText(), ComponentTestJson.Options)!);
    }

    [Fact]
    public async Task ACashbackThatArrived_LowersTheSpending_AndIsNotIncome()
    {
        var b = await CreateAsync();

        var purchase = await PostAsync(b, b.Payment(DateOnly.FromDateTime(Today)));
        var month = await MonthAsync(b, Today);

        purchase.Discount!.Status.Should().Be("received");
        purchase.GrossValue.Should().BeNull();
        var credit = month.Items.Should().ContainSingle(x => x.CashbackOf == purchase.Id.ToString()).Which;
        credit.Id.ToString().Should().Be(purchase.Discount.CreditMovementId);
        credit.Value.Should().Be(80m);
        credit.Transfer.Should().BeNull();
        month.Summary.Month.Expenses.Should().Be(444m);
        month.Summary.Month.Income.Should().Be(0);
        month.Summary.Month.Savings.Should().Be(80m);
        month.Summary.Month.Count.Should().Be(1);
        month.Summary.Filtered.Balance.Should().Be(-444m);
    }

    [Fact]
    public async Task APlannedCashback_CountsAsSavingsOnlyOnceConfirmed()
    {
        var b = await CreateAsync();
        var purchase = await PostAsync(b, b.Payment(DateOnly.FromDateTime(Today.AddDays(40))));
        var before = await MonthAsync(b, Today);

        var confirmed = await b.Owner.PatchAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{purchase.Discount!.CreditMovementId}/status",
            new { status = "realized", date = Today }, ComponentTestJson.Options, Ct);
        var after = await MonthAsync(b, Today);

        purchase.Discount.Status.Should().Be("planned");
        before.Summary.Month.Expenses.Should().Be(524m);
        before.Summary.Month.Savings.Should().Be(0);
        confirmed.EnsureSuccessStatusCode();
        after.Items.Single(x => x.Id == purchase.Id).Discount!.Status.Should().Be("received");
        after.Summary.Month.Expenses.Should().Be(444m);
        after.Summary.Month.Savings.Should().Be(80m);
    }

    [Fact]
    public async Task TheCredit_FollowsThePurchaseThroughEditsAndTheTrash()
    {
        var b = await CreateAsync();
        var purchase = await PostAsync(b, b.Payment(DateOnly.FromDateTime(Today)));
        var edit = new ModifyFinancialMovementInput
        {
            Date = Today, Name = "FINANCIAMENTO", Value = 524m, PaymentMethodId = b.Debit, StatusId = 1, SubCategoryId = b.Financing,
            Discount = new(50m, "cashback", DateOnly.FromDateTime(Today)),
        };

        (await b.Owner.PutAsJsonAsync($"{b.Movements}/{purchase.Id}", edit, ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();
        var edited = await MonthAsync(b, Today);
        (await b.Owner.DeleteAsync($"{b.Movements}/{purchase.Id}", Ct)).EnsureSuccessStatusCode();
        var deleted = await MonthAsync(b, Today);
        (await b.Owner.PostAsync($"{b.Movements}/{purchase.Id}/restore", null, Ct)).EnsureSuccessStatusCode();
        var restored = await MonthAsync(b, Today);
        edit.Discount = null;
        (await b.Owner.PutAsJsonAsync($"{b.Movements}/{purchase.Id}", edit, ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();
        var removed = await MonthAsync(b, Today);

        edited.Summary.Month.Expenses.Should().Be(474m);
        deleted.Items.Should().BeEmpty();
        deleted.Summary.Month.Expenses.Should().Be(0);
        restored.Summary.Month.Expenses.Should().Be(474m);
        removed.Items.Should().ContainSingle();
        removed.Summary.Month.Expenses.Should().Be(524m);
    }

    [Fact]
    public async Task OnACard_TheCashbackGoesToTheBalance_NotToTheInvoice()
    {
        var b = await CreateAsync();

        await PostAsync(b, b.Payment(DateOnly.FromDateTime(Today), b.Card));
        var month = await MonthAsync(b, Today);

        month.Summary.Filtered.Invoice.Should().Be(524m);
        month.Summary.Filtered.Balance.Should().Be(80m);
        month.Summary.Month.Expenses.Should().Be(444m);
    }

    [Fact]
    public async Task TheBudgetActuals_ShowTheRealCost()
    {
        var b = await CreateAsync();
        await PostAsync(b, b.Payment(DateOnly.FromDateTime(Today)));

        var body = await b.Owner.GetStringAsync($"v1/account/{b.AccountId}/budget/{Today.Year}/vs-actual", Ct);

        var line = Descendants(JsonDocument.Parse(body).RootElement)
            .First(x => x.TryGetProperty("id", out var id) && id.GetString() == b.Financing.ToString() && x.TryGetProperty("actual", out _));
        line.GetProperty("actual")[Today.Month - 1].GetDecimal().Should().Be(444m);
    }

    private static IEnumerable<JsonElement> Descendants(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return element;
            foreach (var child in element.EnumerateObject().SelectMany(p => Descendants(p.Value)))
            {
                yield return child;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray().SelectMany(Descendants))
            {
                yield return child;
            }
        }
    }
}
