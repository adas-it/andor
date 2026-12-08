using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.MovementTypes;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>The value of a movement is what was paid; its discount is kept and totalled apart, as savings.</summary>
public sealed class MovementDiscountEndpointsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly MovementDiscountInput StoreBalance = new(18.17m, "store_balance");

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, Guid Market, Guid Salary, Guid Debit)
    {
        public string Movements => $"v1/account/{AccountId}/financial-movement";

        public RegisterFinancialMovementInput Purchase(MovementDiscountInput? discount, Guid? sub = null) => new()
        {
            Date = DateTime.UtcNow, Name = "CONTINENTE", Value = 23.09m, PaymentMethodId = Debit, StatusId = 1,
            SubCategoryId = sub ?? Market, Discount = discount,
        };
    }

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var food = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Supermercado");
        var salary = await CreateSubCategoryAsync(owner, accountId, income.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        return new Budget(accountId, owner, Guid.Parse(market.Id), Guid.Parse(salary.Id), Guid.Parse(debit.Id));
    }

    private static async Task<FinancialMovementOutput> PostAsync(Budget b, RegisterFinancialMovementInput input)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(b.Movements, input, ComponentTestJson.Options, Ct));

    private static async Task<FinancialMovementOutput> GetAsync(Budget b, Guid id)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync($"{b.Movements}/{id}", Ct));

    private static async Task<MovementsSummaryOutput> SummaryAsync(Budget b)
    {
        var today = DateTime.UtcNow;
        var body = await b.Owner.GetStringAsync($"{b.Movements}?year={today.Year}&month={today.Month}", Ct);
        var data = JsonDocument.Parse(body).RootElement.GetProperty("data");
        return JsonSerializer.Deserialize<MovementsSummaryOutput>(data.GetProperty("summary").GetRawText(), ComponentTestJson.Options)!;
    }

    [Fact]
    public async Task ADiscount_IsReturned_AndCountsAsSavings_NeverAsSpending()
    {
        var b = await CreateAsync();

        var created = await PostAsync(b, b.Purchase(StoreBalance));
        var read = await GetAsync(b, created.Id);
        var summary = await SummaryAsync(b);

        read.Value.Should().Be(23.09m);
        read.Discount.Should().Be(new MovementDiscountOutput(18.17m, "store_balance", null));
        read.GrossValue.Should().Be(41.26m);
        summary.Month.Expenses.Should().Be(23.09m);
        summary.Month.Savings.Should().Be(18.17m);
        summary.Month.Income.Should().Be(0);
    }

    [Fact]
    public async Task AnEdit_RemovesTheDiscount_AndRevertingGivesItBack()
    {
        var b = await CreateAsync();
        var created = await PostAsync(b, b.Purchase(StoreBalance));
        var edit = new ModifyFinancialMovementInput
        {
            Date = DateTime.UtcNow, Name = "CONTINENTE", Value = 23.09m, PaymentMethodId = b.Debit, StatusId = 1, SubCategoryId = b.Market,
        };

        var removed = await ReadAsync<FinancialMovementOutput>(
            await b.Owner.PutAsJsonAsync($"{b.Movements}/{created.Id}", edit, ComponentTestJson.Options, Ct));
        var history = await ReadAsync<List<MovementHistoryEventOutput>>(await b.Owner.GetAsync($"{b.Movements}/{created.Id}/history", Ct));
        var savings = (await SummaryAsync(b)).Month.Savings;
        var reverted = await ReadAsync<FinancialMovementOutput>(
            await b.Owner.PostAsync($"{b.Movements}/{created.Id}/history/{history[0].Id}/revert", null, Ct));

        removed.Discount.Should().BeNull();
        removed.GrossValue.Should().BeNull();
        savings.Should().Be(0);
        history[0].Diffs.Should().ContainSingle(d => d.Field == "discount");
        reverted.Discount!.Value.Should().Be(18.17m);
    }

    [Fact]
    public async Task ADiscountOnIncome_OrOfAnUnknownKind_IsRefused()
    {
        var b = await CreateAsync();

        var onIncome = await b.Owner.PostAsJsonAsync(b.Movements, b.Purchase(StoreBalance, b.Salary), ComponentTestJson.Options, Ct);
        var unknown = await b.Owner.PostAsJsonAsync(b.Movements, b.Purchase(new(1, "voucher")), ComponentTestJson.Options, Ct);

        onIncome.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(onIncome)).Code.Should().Be(16_195);
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(unknown)).Code.Should().Be(16_194);
    }
}
