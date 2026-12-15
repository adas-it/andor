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
        d.Spending!.Month.Should().Be(180);
        d.Spending.OnCard.Should().Be(150);
        d.Spending.AccountOutflows.Should().Be(30);
        d.Spending.Planned.Should().Be(40);
        d.Kpis!.PlannedExpenses.Should().Be(140);
        d.Kpis.PlannedIncomeAhead.Should().Be(0, "the month is over");
        d.Kpis.PreviousMonthBalance.Should().Be(0);
        d.Kpis.MonthlyResult.Should().Be(970);
        d.ByCategory.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Total = 180m, OnCard = 150m });

        var card = d.Cards.Should().ContainSingle(c => c.CardId == b.Card).Subject;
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
        paid.Kpis!.PlannedExpenses.Should().Be(40, "the paid invoice is no longer to be paid");
        paid.Spending!.Month.Should().Be(180, "invoice payments never count as spending");
        paid.Spending.AccountOutflows.Should().Be(130);
        paid.Cards.Single(c => c.CardId == b.Card).Invoices.First().Status.Should().Be("paid");
        paid.Cards.Single(c => c.CardId == b.Card).Invoices.First().Payments.Select(p => (p.Name, p.Amount)).Should()
            .Equal(("PAGAMENTO FATURA", 100m));
        paid.OpenCardsTotal.Should().Be(50);
    }

    [Fact]
    public async Task TheInvoice_IsPaidByTheSumOfItsPayments()
    {
        var b = await CreateAsync();
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = On(LastYear, 3, 5), Name = "CONTINENTE", Value = 100, SubCategoryId = Guid.Parse(b.Market),
            PaymentMethodId = Guid.Parse(b.Card), StatusId = 1, Invoice = new MovementInvoiceInput(LastYear, 3),
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var method = await SeedInvoicePaymentAsync(b);

        async Task<DashboardInvoiceOutput> PayAsync(decimal value)
        {
            (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
            {
                Date = On(LastYear, 3, 20), Name = "PAGAMENTO FATURA", Value = value, PaymentMethodId = method, StatusId = 1,
                InvoiceCardId = Guid.Parse(b.Card), Invoice = new MovementInvoiceInput(LastYear, 3),
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
            return (await GetAsync(b, LastYear, 3)).Cards.Single(c => c.CardId == b.Card).Invoices.Single(i => i.Month == 3);
        }

        var partial = await PayAsync(60);
        partial.Status.Should().Be("closed_unpaid");
        (partial.PaidAmount, partial.Remaining).Should().Be((60m, 40m));

        var complete = await PayAsync(40);
        complete.Status.Should().Be("paid");
        (complete.PaidAmount, complete.Remaining).Should().Be((100m, 0m));
        complete.Payments.Should().HaveCount(2);
    }

    [Fact]
    public async Task WhatIsPaidBeyondAnInvoice_IsTakenOffTheNextOnes()
    {
        var b = await CreateAsync();

        async Task PurchaseAsync(int month, decimal value)
            => (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
            {
                Date = On(LastYear, month, 5), Name = "CONTINENTE", Value = value, SubCategoryId = Guid.Parse(b.Market),
                PaymentMethodId = Guid.Parse(b.Card), StatusId = 1, Invoice = new MovementInvoiceInput(LastYear, month),
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        await PurchaseAsync(3, 100);
        await PurchaseAsync(4, 100);
        await PurchaseAsync(6, 80);
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = On(LastYear, 3, 20), Name = "PAGAMENTO FATURA", Value = 230, PaymentMethodId = await SeedInvoicePaymentAsync(b),
            StatusId = 1, InvoiceCardId = Guid.Parse(b.Card), Invoice = new MovementInvoiceInput(LastYear, 3),
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        async Task<DashboardInvoiceOutput> InvoiceAsync(int month)
            => (await GetAsync(b, LastYear, month)).Cards.Single(c => c.CardId == b.Card).Invoices.Single(i => i.Month == month);

        var march = await InvoiceAsync(3);
        (march.CarriedCredit, march.Remaining, march.Excess).Should().Be((0m, 0m, 130m));

        var april = await InvoiceAsync(4);
        (april.CarriedCredit, april.Remaining, april.Excess, april.Status).Should().Be((130m, 0m, 30m, "paid"));

        // May has nothing: what is left goes through it, also when March is before the months read
        var june = await InvoiceAsync(6);
        (june.CarriedCredit, june.Remaining, june.Excess, june.Status).Should().Be((30m, 50m, 0m, "closed_unpaid"));
    }

    [Fact]
    public async Task CurrentMonthForecast_DiscountsTheBillsAndPlanned_AndNotesTheNextInvoice()
    {
        var b = await CreateAsync();
        var (year, month) = (Today.Year, Today.Month);
        _ = await AddAsync(b, "SALARIO", b.Salary, 1000, Today);
        // bought today with the invoice chosen, so the scenario does not depend on the day the test runs
        var next = Today.AddMonths(1);
        foreach (var (name, value, invoice) in new[]
                 {
                     ("CONTINENTE", 100m, new MovementInvoiceInput(year, month)), ("LIDL", 50m, new MovementInvoiceInput(next.Year, next.Month)),
                 })
        {
            (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
            {
                Date = Today, Name = name, Value = value, SubCategoryId = Guid.Parse(b.Market), PaymentMethodId = Guid.Parse(b.Card), StatusId = 1,
                Invoice = invoice,
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        _ = await AddAsync(b, "ALUGUEL", b.Market, 40, On(year, month, 25), status: 2);
        _ = await AddAsync(b, "REEMBOLSO", b.Salary, 200, On(year, month, 28), status: 2);

        var d = await GetAsync(b, year, month);

        d.Balance!.Closed.Should().BeFalse();
        d.Balance.Current.Should().Be(1000);
        d.Balance.ForecastBreakdown.Invoices.Should().ContainSingle().Which.Amount.Should().Be(100);
        d.Balance.ForecastBreakdown.Notes.Should().ContainSingle().Which.Amount.Should().Be(50);
        d.Balance.Forecast.Should().Be(1000 - 100 - 40 + 200);
    }

    [Fact]
    public async Task RealizedMovementDatedAfterToday_EntersTheForecastAndTheProjectedLine()
    {
        var b = await CreateAsync();
        var (year, month) = (Today.Year, Today.Month);
        var monthEnd = On(year, month, DateTime.DaysInMonth(year, month));
        _ = await AddAsync(b, "SALARIO", b.Salary, 1000, Today);
        // realized on the last day of the month: after today (the balance counts up to today) unless today is that day
        _ = await AddAsync(b, "DFS", b.Salary, 300, monthEnd);
        _ = await AddAsync(b, "RENT", b.Market, 100, monthEnd);

        var d = await GetAsync(b, year, month);

        d.Balance!.Forecast.Should().Be(1000 + 300 - 100, "what is realized for a day after today is still to come in the balance");
        d.Balance.Series.Last().Balance.Should().Be(d.Balance.Forecast, "the last point of the line is the forecast");
        if (Today.Day < monthEnd.Day)
        {
            d.Balance.Current.Should().Be(1000);
            d.Balance.Series.Single(p => p.Projected && p.Date == monthEnd.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).Balance.Should().Be(1200);
        }
    }

    [Fact]
    public async Task FutureMonthForecast_AddsUpEverythingFromTheCurrentMonth()
    {
        var b = await CreateAsync();
        var first = new DateTime(Today.Year, Today.Month, 1, 12, 0, 0, DateTimeKind.Utc);
        var second = first.AddMonths(2);
        _ = await AddAsync(b, "SALARIO", b.Salary, 1000, Today);
        _ = await AddAsync(b, "ESTE MES", b.Market, 10, first.AddDays(27), status: 2);
        _ = await AddAsync(b, "PROXIMO", b.Market, 20, first.AddMonths(1), status: 2);
        _ = await AddAsync(b, "ESCOLHIDO", b.Market, 40, second, status: 2);
        _ = await AddAsync(b, "REEMBOLSO", b.Salary, 200, first.AddMonths(1), status: 2);
        _ = await AddAsync(b, "DEPOIS", b.Market, 80, first.AddMonths(3), status: 2);
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = Today, Name = "CONTINENTE", Value = 100, SubCategoryId = Guid.Parse(b.Market), PaymentMethodId = Guid.Parse(b.Card), StatusId = 1,
            Invoice = new MovementInvoiceInput(first.AddMonths(1).Year, first.AddMonths(1).Month),
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var d = await GetAsync(b, second.Year, second.Month);

        d.Balance!.ForecastBreakdown.PlannedExpenses.Should().Be(70);
        d.Balance.ForecastBreakdown.PlannedIncome.Should().Be(200);
        d.Balance.ForecastBreakdown.Invoices.Should().ContainSingle("the invoice of the month in between still has to be paid").Which.Amount.Should().Be(100);
        d.Balance.Forecast.Should().Be(1000 - 100 - 70 + 200);
        d.Kpis!.PlannedExpenses.Should().Be(40, "the month's own numbers stay about the month");
        (await GetAsync(b, Today.Year, Today.Month)).Balance!.Forecast.Should().Be(1000 - 10);
    }

    [Fact]
    public async Task PastMonth_ClosesWithItsBalance_AndWhatWasLeftPlanned()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, "SALARIO", b.Salary, 1000, On(LastYear, 3, 1));
        _ = await AddAsync(b, "CONTINENTE", b.Market, 100, On(LastYear, 3, 5), b.Card);
        _ = await AddAsync(b, "ALUGUEL", b.Market, 40, On(LastYear, 3, 25), status: 2);
        _ = await AddAsync(b, "DEPOIS", b.Salary, 500, On(LastYear, 4, 1));

        var march = await GetAsync(b, LastYear, 3);
        var before = await GetAsync(b, LastYear, 2);

        march.Balance!.Closed.Should().BeTrue();
        march.Balance.Current.Should().Be(1000, "what came after the month is not part of it");
        march.Balance.Forecast.Should().Be(1000 - 100 - 40, "the unpaid invoice and the expense left planned still count");
        march.Balance.ForecastBreakdown.PlannedExpenses.Should().Be(40);
        march.Balance.ForecastBreakdown.Invoices.Should().ContainSingle().Which.Amount.Should().Be(100);
        march.Balance.ForecastBreakdown.Notes.Should().BeEmpty();
        before.Balance!.Current.Should().Be(0, "nothing had happened yet");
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
        d.Cards.Single(c => c.CardId == b.Card).Invoices.Single(i => i.Month == 3).StatementAmount.Should().Be(123.45m);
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

    [Fact]
    public async Task PastMonth_ReadsTheMonth_AndTheUpcomingWindowFromToday()
    {
        var b = await CreateAsync();
        _ = await AddAsync(b, "PRIMEIRO DIA", b.Market, 20, new DateTime(LastYear, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        _ = await AddAsync(b, "ULTIMO DIA", b.Market, 10, new DateTime(LastYear, 3, 31, 23, 59, 0, DateTimeKind.Utc));
        _ = await AddAsync(b, "FEVEREIRO", b.Market, 40, new DateTime(LastYear, 2, 28, 23, 59, 0, DateTimeKind.Utc));
        _ = await AddAsync(b, "ABRIL", b.Market, 80, new DateTime(LastYear, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        _ = await AddAsync(b, "AGUA", b.Market, 25, Today.AddDays(3), status: 2);
        _ = await AddAsync(b, "LUZ", b.Market, 35, Today.AddDays(20), status: 2);

        var d = await GetAsync(b, LastYear, 3);

        d.Spending.Should().BeEquivalentTo(new { Month = 30m }, "the first and the last day of the month count, the days around it do not");
        d.ByCategory.Should().ContainSingle().Which.Total.Should().Be(30);
        (d.Weekly?.Rows ?? []).Should().ContainSingle().Which.Cells.Sum(c => c.Amount).Should().Be(30);
        d.Upcoming.Select(u => u.Name).Should().Equal(["AGUA"], "the upcoming window starts today whatever the month shown");
    }

    [Fact]
    public async Task Between_ReadsBothWindows_FromTheirStartUpToTheirEnd_AndSplitLines()
    {
        var b = await CreateAsync();
        var bakery = await CreateSubCategoryAsync(b.Owner, b.AccountId, b.FoodId, "Padaria");
        DateTime At(int month, int day, int hour = 0, int minute = 0) => new(LastYear, month, day, hour, minute, 0, DateTimeKind.Utc);
        foreach (var (name, date) in new[]
                 {
                     ("MAIO", At(5, 31, 23, 59)), ("JUNHO 1", At(6, 1)), ("JUNHO 30", At(6, 30, 23, 59)), ("JULHO", At(7, 1)),
                     ("SETEMBRO", At(9, 1)),
                 })
        {
            _ = await AddAsync(b, name, b.Market, 10, date);
        }

        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = At(8, 10, 12), Name = "AGOSTO", Value = 30, PaymentMethodId = Guid.Parse(b.Debit), StatusId = 1,
            Lines = [new(Guid.Parse(b.Market), 20), new(Guid.Parse(bakery.Id), 10)],
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var queries = scope.ServiceProvider.GetRequiredService<IDashboardQueries>();
        var june = new DateWindow(At(6, 1), At(7, 1));

        var read = await queries.BetweenAsync(b.AccountId, june, new DateWindow(At(8, 1), At(9, 1)), TestContext.Current.CancellationToken);
        read.Select(m => m.Name).Should().BeEquivalentTo(["JUNHO 1", "JUNHO 30", "AGOSTO"], "a window includes its start and excludes its end");
        read.Single(m => m.Name == "JUNHO 1").Should().BeEquivalentTo(new
        {
            Value = 10m, PaymentMethodKind = PaymentMethodKind.Debit, PaymentMethodName = "Débito", IsSplit = false, IsCreditPurchase = false,
            SubCategory = new { Name = "Supermercado", Category = new { Name = "Alimentação" } },
        });
        var split = read.Single(m => m.Name == "AGOSTO");
        split.IsSplit.Should().BeTrue();
        split.SubCategory.Should().BeNull();
        split.Lines.Select(l => (l.SubCategory.Name, CategoryName: l.SubCategory.Category?.Name, l.Value))
            .Should().BeEquivalentTo(new (string?, string?, decimal)[] { ("Supermercado", "Alimentação", 20m), ("Padaria", "Alimentação", 10m) });

        (await queries.BetweenAsync(b.AccountId, june, new DateWindow(At(6, 15), At(7, 2)), TestContext.Current.CancellationToken))
            .Select(m => m.Name).Should().BeEquivalentTo(["JUNHO 1", "JUNHO 30", "JULHO"], "overlapping windows read each movement once");

        var d = await GetAsync(b, LastYear, 8);
        d.ByCategory.Should().ContainSingle().Which.Total.Should().Be(30);
        (d.Weekly?.Rows ?? []).Select(r => (r.SubCategory, Total: r.Cells.Sum(c => c.Amount)))
            .Should().BeEquivalentTo(new[] { ("Supermercado", 20m), ("Padaria", 10m) });
    }

    [Fact]
    public async Task InvoiceReads_KeepExactlyTheInvoicesOfTheWindow_AcrossTheYearBoundary()
    {
        // closes on 10, due on 20: a purchase after the 10th goes to the next month's invoice (December → January)
        var b = await CreateAsync();
        var other = await CreatePaymentMethodAsync(b.Owner, b.AccountId,
            new CreatePaymentMethodInput { Name = "Itaú", Kind = 3, ClosingDay = 10, DueDay = 20 });
        var before = LastYear - 1;
        _ = await AddAsync(b, "NOVEMBRO", b.Market, 1, On(before, 11, 5), b.Card); // invoice Nov
        _ = await AddAsync(b, "DEZEMBRO", b.Market, 2, On(before, 12, 5), b.Card); // invoice Dec
        _ = await AddAsync(b, "DEZEMBRO TARDE", b.Market, 4, On(before, 12, 15), b.Card); // invoice Jan of the next year
        _ = await AddAsync(b, "JANEIRO", b.Market, 8, On(LastYear, 1, 5), b.Card); // invoice Jan
        _ = await AddAsync(b, "FEVEREIRO", b.Market, 16, On(LastYear, 1, 15), b.Card); // invoice Feb
        _ = await AddAsync(b, "OUTRO CARTAO", b.Market, 32, On(LastYear, 1, 5), other.Id);
        _ = await AddAsync(b, "DEBITO", b.Market, 64, On(LastYear, 1, 5));

        var invoicePayment = await SeedInvoicePaymentAsync(b);
        foreach (var (paid, year, month, status) in new[]
                 {
                     (b.Card, before, 11, 1), (b.Card, before, 12, 1), (b.Card, LastYear, 1, 2), (b.Card, LastYear, 2, 1), (other.Id, LastYear, 1, 1),
                 })
        {
            (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
            {
                Date = On(year, month, 20), Name = "PAGAMENTO FATURA", Value = 1, PaymentMethodId = invoicePayment, StatusId = status,
                InvoiceCardId = Guid.Parse(paid), Invoice = new MovementInvoiceInput(year, month),
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        using var scope = _factory.Services.CreateScope();
        var queries = scope.ServiceProvider.GetRequiredService<IDashboardQueries>();
        var card = Guid.Parse(b.Card);
        var december = MonthIndex.Of(before, 12);
        var january = MonthIndex.Of(LastYear, 1);

        var purchases = await queries.InvoicePurchasesAsync(b.AccountId, [card], december, january, TestContext.Current.CancellationToken);
        purchases.Select(p => (p.Name, p.InvoiceYear, p.InvoiceMonth)).Should().Equal(
            [("DEZEMBRO", before, 12), ("DEZEMBRO TARDE", LastYear, 1), ("JANEIRO", LastYear, 1)],
            "November and February share a year with the window but are outside it; ordered by date");
        purchases.Should().OnlyContain(p => p.IsCreditPurchase);
        (await queries.InvoicePurchasesAsync(b.AccountId, [card], january, january, TestContext.Current.CancellationToken))
            .Select(p => p.Name).Should().Equal("DEZEMBRO TARDE", "JANEIRO");

        (await queries.InvoicePaymentsAsync(b.AccountId, [card], december, january, TestContext.Current.CancellationToken))
            .Select(p => new DashboardInvoice(p.CardId, p.Year, p.Month)).Distinct().Should().Equal([new DashboardInvoice(card, before, 12)], "January's payment is only planned and the other card was not asked");
        (await queries.InvoicePaymentsAsync(b.AccountId, [card, Guid.Parse(other.Id)], january, MonthIndex.Of(LastYear, 2),
                TestContext.Current.CancellationToken))
            .Select(p => new DashboardInvoice(p.CardId, p.Year, p.Month)).Distinct().Should().BeEquivalentTo(new[] { new DashboardInvoice(card, LastYear, 2), new DashboardInvoice(Guid.Parse(other.Id), LastYear, 1) });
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
