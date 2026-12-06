using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.Dashboard;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Domain.ValuesObjects;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec dashboard: GET dashboard, PATCH status, PUT invoice statement.</summary>
public sealed class DashboardTests : IAsyncLifetime
{
    private static readonly int LastYear = DateTime.UtcNow.Year - 1;
    private static readonly DateTime Today = DateTime.UtcNow.Date.AddHours(12);
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, BudgetVsActualTests.Unlimited());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Market, string Salary, string FoodId, string Debit, string Card);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync("EUR");
        var food = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Supermercado");
        var salary = await CreateSubCategoryAsync(owner, accountId, income.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        // closes on 10, due on 20: the invoice of a month is due in that same month
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 10, DueDay = 20 });
        return new Budget(accountId, owner, market.Id, salary.Id, food.Id, debit.Id, card.Id);
    }

    private static DateTime On(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<FinancialMovementOutput> AddAsync(Budget b, string name, string sub, decimal value, DateTime date, string? method = null,
        int status = 1)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = date, Name = name, Value = value, SubCategoryId = Guid.Parse(sub), PaymentMethodId = Guid.Parse(method ?? b.Debit),
                StatusId = status,
            }, ComponentTestJson.Options));

    private static async Task<DashboardOutput> GetAsync(Budget b, int year, int month, int upcomingDays = 15)
        => await ReadAsync<DashboardOutput>(await b.Owner.GetAsync(
            $"v1/account/{b.AccountId}/dashboard?year={year}&month={month}&upcomingDays={upcomingDays}"));

    [Fact]
    public async Task BalanceForecastSpendingAndCards_FollowTheCardRules()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, "SALARIO", b.Salary, 1000, On(LastYear, 3, 1));
        _ = await AddAsync(b, "PINGO DOCE", b.Market, 30, On(LastYear, 3, 8));
        _ = await AddAsync(b, "CONTINENTE", b.Market, 100, On(LastYear, 3, 5), b.Card); // invoice March, due 20/03
        _ = await AddAsync(b, "LIDL", b.Market, 50, On(LastYear, 3, 15), b.Card); // invoice April, due 20/04
        _ = await AddAsync(b, "ALUGUEL", b.Market, 40, On(LastYear, 3, 25), status: 2);
        _ = await AddAsync(b, "REEMBOLSO", b.Salary, 200, On(LastYear, 3, 28), status: 2);

        var d = await GetAsync(b, LastYear, 3);

        d.Locked.Should().BeFalse();
        d.Currency.Should().Be("EUR");
        d.Balance!.Current.Should().Be(970, "income − debit expenses; card purchases leave only through invoice payments");
        d.Balance.ForecastBreakdown.Invoices.Should().ContainSingle().Which.Amount.Should().Be(100);
        d.Balance.ForecastBreakdown.Notes.Should().ContainSingle().Which.Amount.Should().Be(50);
        d.Balance.Forecast.Should().Be(970 - 100 - 40 + 200);
        d.Spending!.Month.Should().Be(180);
        d.Spending.OnCard.Should().Be(150);
        d.Spending.AccountOutflows.Should().Be(30);
        d.Spending.Planned.Should().Be(40);
        d.Kpis!.PlannedExpenses.Should().Be(140);
        d.Kpis.PlannedIncomeAhead.Should().Be(0, "the month is over");
        d.Kpis.PreviousMonthBalance.Should().Be(0);
        d.Kpis.MonthlyResult.Should().Be(970);
        d.ByCategory.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Total = 180m, OnCard = 150m });

        var card = d.Cards.Should().ContainSingle().Subject;
        card.Invoices.Select(i => (i.Month, i.Status, i.Total)).Should().Equal((3, "closed_unpaid", 100m), (4, "closed_unpaid", 50m));
        d.OpenCardsTotal.Should().Be(150);

        // pay the March invoice: it leaves the forecast and the balance goes down by its amount
        var invoicePayment = await SeedInvoicePaymentAsync(b);
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = On(LastYear, 3, 20), Name = "PAGAMENTO FATURA", Value = 100, PaymentMethodId = invoicePayment, StatusId = 1,
            InvoiceCardId = Guid.Parse(b.Card), Invoice = new MovementInvoiceInput(LastYear, 3),
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var paid = await GetAsync(b, LastYear, 3);
        paid.Balance!.Current.Should().Be(870);
        paid.Balance.ForecastBreakdown.Invoices.Should().BeEmpty();
        paid.Spending!.Month.Should().Be(180, "invoice payments never count as spending");
        paid.Spending.AccountOutflows.Should().Be(130);
        paid.Cards.Single().Invoices.First().Status.Should().Be("paid");
        paid.OpenCardsTotal.Should().Be(50);
    }

    [Fact]
    public async Task Upcoming_UsesTheWindow_AndMarkPaidRealizesTheMovement()
    {
        var b = await CreateAsync();
        var soon = await AddAsync(b, "AGUA", b.Market, 20, Today.AddDays(3), status: 2);
        _ = await AddAsync(b, "LUZ", b.Market, 30, Today.AddDays(10), status: 2);
        _ = await AddAsync(b, "ESCOLA", b.Market, 40, Today.AddDays(20), status: 2);

        (await GetAsync(b, Today.Year, Today.Month, 7)).Upcoming.Select(u => u.Name).Should().Equal("AGUA");
        (await GetAsync(b, Today.Year, Today.Month, 15)).Upcoming.Should().HaveCount(2);
        (await GetAsync(b, Today.Year, Today.Month, 30)).Upcoming.Should().HaveCount(3);

        var changed = await ReadAsync<FinancialMovementOutput>(await b.Owner.PatchAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{soon.Id}/status", new ChangeMovementStatusInput("realized", Today),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        changed.StatusCode.Should().Be("realized");
        changed.Date.Date.Should().Be(Today.Date);
        (await GetAsync(b, Today.Year, Today.Month, 7)).Upcoming.Should().BeEmpty();

        (await b.Owner.PatchAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{soon.Id}/status",
            new ChangeMovementStatusInput("done", null), ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Statement_IsSaved_AndComesBackOnTheInvoice()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, "CONTINENTE", b.Market, 100, On(LastYear, 3, 5), b.Card);

        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/payment-method/{b.Card}/invoices/{LastYear}/3/statement",
            new InvoiceStatementInput(123.45m), ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/payment-method/{b.Card}/invoices/{LastYear}/3/statement",
            new InvoiceStatementInput(-1), ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var d = await GetAsync(b, LastYear, 3);
        d.Cards.Single().Invoices.Single(i => i.Month == 3).StatementAmount.Should().Be(123.45m);
    }

    [Fact]
    public async Task BudgetBlock_CountsCategoriesOverTheBudget_AndRecentIsByCreation()
    {
        var b = await CreateAsync();
        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{LastYear}", new SaveAnnualBudgetInput
        {
            Version = 0,
            Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Market), Enumerable.Repeat(100m, 12).ToArray())],
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        _ = await AddAsync(b, "PRIMEIRO", b.Market, 150, On(LastYear, 3, 20));
        _ = await AddAsync(b, "SEGUNDO", b.Market, 10, On(LastYear, 3, 1));

        var d = await GetAsync(b, LastYear, 3);

        d.Budget!.Planned.Should().Be(100);
        d.Budget.Actual.Should().Be(160);
        d.Budget.OverCount.Should().Be(1);
        d.Budget.Top.Single().CategoryId.Should().Be(b.FoodId);
        d.Recent.Select(r => r.Name).Should().Equal("SEGUNDO", "PRIMEIRO");
    }

    [Fact]
    public async Task MonthOutOfThePlanHistory_ReturnsOnlyLocked()
    {
        var b = await CreateAsync();
        // old movements are written before the plan limits the history: writes in locked months are refused (avisos-limite)
        _ = await AddAsync(b, "SALARIO", b.Salary, 1000, On(LastYear, 3, 1));
        await _factory.PublishPlansAsync(2, BudgetVsActualTests.Unlimited(historyMonths: 2));

        var d = await GetAsync(b, LastYear, 3);

        d.Locked.Should().BeTrue();
        d.Balance.Should().BeNull();
        d.Recent.Should().BeEmpty();
    }

    [Fact]
    public void Weeks_AreCutAtTheMonthEdges()
    {
        // September 2026 starts on a Tuesday
        var weeks = MonthWeeks.Of(2026, 9);
        weeks.First().Should().Be((new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 6)));
        weeks[1].Should().Be((new DateOnly(2026, 9, 7), new DateOnly(2026, 9, 13)));
        weeks.Last().Should().Be((new DateOnly(2026, 9, 28), new DateOnly(2026, 9, 30)));
        MonthWeeks.Of(2026, 2).Should().HaveCount(5); // Feb 2026: Sun 1st → week 1 is a single day
    }

    private async Task<Guid> SeedInvoicePaymentAsync(Budget b)
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            if (!await context.Set<PaymentMethod>().AnyAsync(x => x.Kind == PaymentMethodKind.InvoicePayment))
            {
                var (_, template) = PaymentMethod.New(PaymentMethodId.New(), "payment_method_invoice_payment", Description.Empty,
                    PaymentMethodKind.InvoicePayment, null);
                _ = context.Set<PaymentMethod>().Add(template!);
                _ = await context.SaveChangesAsync();
            }
        }

        (await b.Owner.PostAsync($"v1/account/{b.AccountId}/seed", null)).EnsureSuccessStatusCode();
        var methods = await ListAsync<PaymentMethodOutput>(b.Owner, $"v1/account/{b.AccountId}/payment-method");
        return Guid.Parse(methods.Single(x => x.Kind == 9).Id);
    }
}
