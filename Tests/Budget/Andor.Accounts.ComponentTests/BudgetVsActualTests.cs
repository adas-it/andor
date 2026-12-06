using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Domain.ValuesObjects;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec Orçado x Realizado: GET budget/{year}/vs-actual.</summary>
public sealed class BudgetVsActualTests : IAsyncLifetime
{
    private static readonly int LastYear = DateTime.UtcNow.Year - 1;
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    /// <summary>The free plan without the history limit, so last year is fully visible.</summary>
    internal static PlanSnapshotInput Unlimited(string code = "free", long? historyMonths = null)
        => FreePlan with
        {
            Code = code,
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Limits.HistoryMonths] = historyMonths },
        };

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, Unlimited());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Market, string Restaurant, string Salary, string FoodId,
        string Debit, string Card);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync("EUR");
        var food = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Supermercado");
        var restaurant = await CreateSubCategoryAsync(owner, accountId, food.Id, "Restaurante");
        var salary = await CreateSubCategoryAsync(owner, accountId, income.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 20, DueDay = 28 });
        return new Budget(accountId, owner, market.Id, restaurant.Id, salary.Id, food.Id, debit.Id, card.Id);
    }

    private static DateTime On(int year, int month, int day = 10) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<FinancialMovementOutput> AddAsync(Budget b, string name, string sub, decimal value, DateTime date, string? method = null,
        int status = 1)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = date, Name = name, Value = value, SubCategoryId = Guid.Parse(sub), PaymentMethodId = Guid.Parse(method ?? b.Debit),
                StatusId = status,
            }, ComponentTestJson.Options));

    private static Task<HttpResponseMessage> PlanAsync(Budget b, int year, params (string Sub, decimal EveryMonth)[] lines)
        => b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{year}",
            new SaveAnnualBudgetInput
            {
                Version = 0,
                Lines = [.. lines.Select(l => new AnnualBudgetLineInput(Guid.Parse(l.Sub), Enumerable.Repeat(l.EveryMonth, 12).ToArray()))],
            }, ComponentTestJson.Options);

    private static async Task<BudgetVsActualOutput> GetAsync(HttpClient client, Guid accountId, int year)
        => await ReadAsync<BudgetVsActualOutput>(await client.GetAsync($"v1/account/{accountId}/budget/{year}/vs-actual"));

    private static BudgetVsActualSubCategoryOutput Sub(BudgetVsActualOutput output, string id)
        => output.Sections.SelectMany(s => s.Categories).SelectMany(c => c.SubCategories).Single(s => s.Id == id);

    [Fact]
    public async Task Actual_CountsSplitByLine_CardByDate_AndLeavesOutInvoicePaymentsPlannedAndDeleted()
    {
        var b = await CreateAsync();
        (await PlanAsync(b, LastYear, (b.Market, 300))).EnsureSuccessStatusCode();

        _ = await AddAsync(b, "CONTINENTE", b.Market, 100, On(LastYear, 3));
        _ = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = On(LastYear, 3), Name = "PINGO DOCE", Value = 50, PaymentMethodId = Guid.Parse(b.Debit), StatusId = 1,
                Lines = [new MovementLineInput(Guid.Parse(b.Market), 30), new MovementLineInput(Guid.Parse(b.Restaurant), 20)],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        _ = await AddAsync(b, "LIDL", b.Market, 40, On(LastYear, 3, 25), b.Card); // card: counts in March (purchase date)
        _ = await AddAsync(b, "FUTURO", b.Market, 999, On(LastYear, 3), status: 2); // planned
        var deleted = await AddAsync(b, "APAGADO", b.Market, 777, On(LastYear, 3));
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{deleted.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var invoicePayment = await SeedInvoicePaymentAsync(b);
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = On(LastYear, 3), Name = "PAGAMENTO FATURA", Value = 40, PaymentMethodId = invoicePayment, StatusId = 1,
            InvoiceCardId = Guid.Parse(b.Card), Invoice = new MovementInvoiceInput(LastYear, 4),
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var output = await GetAsync(b.Owner, b.AccountId, LastYear);

        output.Currency.Should().Be("EUR");
        output.CurrentMonth.Should().BeNull();
        output.HasBudget.Should().BeTrue();
        output.LockedMonths.Should().BeEmpty();
        Sub(output, b.Market).Planned[2].Should().Be(300);
        Sub(output, b.Market).Actual[2].Should().Be(100 + 30 + 40);
        Sub(output, b.Market).Actual[0].Should().Be(0, "a closed month without movements is 0, not null");
        Sub(output, b.Restaurant).Planned[2].Should().Be(0, "spending without a plan shows planned 0");
        Sub(output, b.Restaurant).Actual[2].Should().Be(20);
        output.Sections.Select(s => s.Type).Should().Equal("expense");
        output.Sections.Single().Categories.Single().Name.Should().Be("Alimentação");
    }

    [Fact]
    public async Task CarryOver_Accumulates_AndFutureMonthsAreNull()
    {
        var b = await CreateAsync();
        var year = DateTime.UtcNow.Year;
        var month = DateTime.UtcNow.Month;
        _ = await AddAsync(b, "SALARIO", b.Salary, 1000, On(year, 1, 5));
        _ = await AddAsync(b, "CONTINENTE", b.Market, 200, On(year, 1, 6));
        if (month >= 2)
        {
            _ = await AddAsync(b, "SALARIO", b.Salary, 1000, On(year, 2, 5));
        }

        var output = await GetAsync(b.Owner, b.AccountId, year);

        output.CurrentMonth.Should().Be(month);
        output.HasBudget.Should().BeFalse();
        output.CarryOver[0].Should().Be(0);
        if (month >= 2)
        {
            output.CarryOver[1].Should().Be(800);
        }

        if (month >= 3)
        {
            output.CarryOver[2].Should().Be(1800);
        }

        if (month <= 10)
        {
            Sub(output, b.Salary).Actual[month].Should().BeNull("the next month is in the future");
            output.CarryOver[month + 1].Should().BeNull();
        }

        output.Sections.Select(s => s.Type).Should().Equal("income", "expense");
    }

    [Fact]
    public async Task MonthsOutOfThePlanHistory_AreLocked_WithoutValues()
    {
        var b = await CreateAsync();
        // old movements are written before the plan limits the history: writes in locked months are refused (avisos-limite)
        (await PlanAsync(b, LastYear, (b.Market, 300))).EnsureSuccessStatusCode();
        _ = await AddAsync(b, "CONTINENTE", b.Market, 100, On(LastYear, 3));
        await _factory.PublishPlansAsync(2, Unlimited(historyMonths: 2));

        var output = await GetAsync(b.Owner, b.AccountId, LastYear);

        var window = HistoryWindow.Of(2, DateOnly.FromDateTime(DateTime.UtcNow));
        output.LockedMonths.Should().Equal(window.LockedMonths(LastYear));
        output.LockedMonths.Should().Contain(3);
        Sub(output, b.Market).Actual[2].Should().BeNull();
        Sub(output, b.Market).Planned[2].Should().BeNull();
        output.CarryOver[3].Should().BeNull();
    }

    [Fact]
    public async Task Viewer_Reads_AndAnotherAccountCannot()
    {
        var b = await CreateAsync();
        var (viewer, _) = await Api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Viewer);
        var (_, outsider, _) = await Api.CreateBudgetAsync();

        (await viewer.GetAsync($"v1/account/{b.AccountId}/budget/{LastYear}/vs-actual", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await outsider.GetAsync($"v1/account/{b.AccountId}/budget/{LastYear}/vs-actual", TestContext.Current.CancellationToken)).StatusCode
            .Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MovementList_FiltersByCategorySubCategoryAndCardInvoice()
    {
        var b = await CreateAsync();
        var today = DateTime.UtcNow.Date.AddHours(12);
        _ = await AddAsync(b, "CONTINENTE", b.Market, 10, today);
        _ = await AddAsync(b, "TASCA", b.Restaurant, 20, today, b.Card);
        var bySub = await ListAsync<FinancialMovementOutput>(b.Owner,
            $"v1/account/{b.AccountId}/financial-movement?year={today.Year}&month={today.Month}&subCategory={b.Market}");
        bySub.Select(x => x.Name).Should().Equal("CONTINENTE");

        var byCategory = await ListAsync<FinancialMovementOutput>(b.Owner,
            $"v1/account/{b.AccountId}/financial-movement?year={today.Year}&month={today.Month}&category={b.FoodId}");
        byCategory.Should().HaveCount(2);

        var tasca = byCategory.Single(x => x.Name == "TASCA");
        var invoice = $"{tasca.Invoice!.Year:D4}-{tasca.Invoice.Month:D2}";
        var byInvoice = await ListAsync<FinancialMovementOutput>(b.Owner,
            $"v1/account/{b.AccountId}/financial-movement?card={b.Card}&invoice={invoice}");
        byInvoice.Select(x => x.Name).Should().Equal("TASCA");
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
