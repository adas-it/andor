using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CashFlows;
using Andor.Accounts.Domain.CashFlows.Repositories;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.ComponentTests.Common;
using Andor.Foundation.Domain.ValuesObjects;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>The cash flow of a month and the financial/category summaries behind the reports screens.</summary>
public sealed class AccountReportsTests : IAsyncLifetime
{
    private static readonly DateTime Today = DateTime.UtcNow.Date.AddHours(12);
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Groceries, string Salary, string Debit);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var food = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var groceries = await CreateSubCategoryAsync(owner, accountId, food.Id, "Mercado");
        var salary = await CreateSubCategoryAsync(owner, accountId, income.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new() { Name = "Débito", Kind = 6 });
        return new Budget(accountId, owner, groceries.Id, salary.Id, debit.Id);
    }

    private async Task PersistCashFlowAsync(Guid accountId, int year, int month, decimal opening, decimal deposit)
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsCashFlowRepository>();
        var (_, row) = CashFlow.New(AccountId.Load(accountId), Year.Load(year), Month.Load(month), opening);
        row!.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Accomplished, deposit);
        await repository.PersistAsync(row, TestContext.Current.CancellationToken);
    }

    private static async Task<HttpResponseMessage> PostMovementAsync(Budget b, string name, string sub, decimal value, int status = 1)
        => await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = Today, Name = name, Value = value, SubCategoryId = Guid.Parse(sub), PaymentMethodId = Guid.Parse(b.Debit), StatusId = status,
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

    private static Task<HttpResponseMessage> GetAsync(Budget b, string report)
        => b.Owner.GetAsync($"v1/account/{b.AccountId}/{report}?year={Today.Year}&month={Today.Month}", TestContext.Current.CancellationToken);

    [Fact]
    public async Task CashFlow_OfAMonthWithARow_ComesFromTheProjection()
    {
        var b = await CreateAsync();
        await PersistCashFlowAsync(b.AccountId, Today.Year, Today.Month, opening: 100m, deposit: 250m);

        var flow = await ReadAsync<CashFlowOutput>(await GetAsync(b, "cash-flow"));

        flow.FinalBalancePreviousMonth.Should().Be(100m);
        flow.MonthRevenues.Should().Be(250m);
        flow.AccountBalance.Should().Be(350m);
        flow.BalanceForecast.Should().Be(350m);
    }

    [Fact]
    public async Task CashFlow_OfAMonthWithoutARow_OpensWithTheLastClosingBalance()
    {
        var b = await CreateAsync();
        var earlier = Today.AddMonths(-2);
        await PersistCashFlowAsync(b.AccountId, earlier.Year, earlier.Month, opening: 0m, deposit: 80m);

        var flow = await ReadAsync<CashFlowOutput>(await GetAsync(b, "cash-flow"));

        flow.FinalBalancePreviousMonth.Should().Be(80m);
        flow.MonthRevenues.Should().Be(0m);
        flow.Expenses.Should().Be(0m);
    }

    [Fact]
    public async Task CashFlow_OfANewAccount_IsAllZeros()
    {
        var b = await CreateAsync();

        var flow = await ReadAsync<CashFlowOutput>(await GetAsync(b, "cash-flow"));

        flow.FinalBalancePreviousMonth.Should().Be(0m);
        flow.AccountBalance.Should().Be(0m);
        flow.Month.Should().Be(Today.Month);
        flow.Year.Should().Be(Today.Year);
    }

    [Fact]
    public async Task FinancialSummary_AddsTheRealizedMovementsBySubCategory_AndLeavesTheExpectedOnesOut()
    {
        var b = await CreateAsync();
        (await PostMovementAsync(b, "Feira", b.Groceries, 40m)).EnsureSuccessStatusCode();
        (await PostMovementAsync(b, "Mercado", b.Groceries, 60m)).EnsureSuccessStatusCode();
        (await PostMovementAsync(b, "Salário", b.Salary, 1_000m)).EnsureSuccessStatusCode();
        (await PostMovementAsync(b, "Planejado", b.Groceries, 500m, status: 2)).EnsureSuccessStatusCode();

        var summary = await ReadAsync<List<FinancialSummariesOutput>>(await GetAsync(b, "financial-summary"));

        summary.Should().HaveCount(2);
        var groceries = summary.Single(s => s.SubCategory!.Value == "Mercado");
        (groceries.Week1 + groceries.Week2 + groceries.Week3 + groceries.Week4 + groceries.Week5).Should().Be(100m);
        groceries.CategoryType.Key.Should().Be(MovementType.MoneySpending.Key);
        summary.Select(s => s.CategoryType.Key).Should().BeInAscendingOrder();
        var salary = summary.Single(s => s.SubCategory!.Value == "Salário");
        (salary.Week1 + salary.Week2 + salary.Week3 + salary.Week4 + salary.Week5).Should().Be(1_000m);
    }

    [Fact]
    public async Task CategorySummary_AddsTheRealizedMovementsByCategory()
    {
        var b = await CreateAsync();
        (await PostMovementAsync(b, "Feira", b.Groceries, 40m)).EnsureSuccessStatusCode();
        (await PostMovementAsync(b, "Mercado", b.Groceries, 60m)).EnsureSuccessStatusCode();
        (await PostMovementAsync(b, "Planejado", b.Groceries, 500m, status: 2)).EnsureSuccessStatusCode();

        var summary = await ReadAsync<List<CategorySummariesOutput>>(await GetAsync(b, "category-summary"));

        var food = Assert.Single(summary);
        food.Category!.Value.Should().Be("Alimentação");
        food.Value.Should().Be(100m);
    }

    [Theory]
    [InlineData("cash-flow")]
    [InlineData("financial-summary")]
    [InlineData("category-summary")]
    public async Task Reports_AreNotShownToSomeoneWhoIsNotAMember(string report)
    {
        var b = await CreateAsync();
        var stranger = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));

        var response = await stranger.GetAsync($"v1/account/{b.AccountId}/{report}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.BadRequest);
    }
}
