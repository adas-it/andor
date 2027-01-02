using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.MovementTypes;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>"Repetir todo mês" (adicionar movimentação §3) and the name autocomplete (§2.2).</summary>
public sealed class RecurringMovementsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Internet, string Debit, string Card);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var telecom = await CreateCategoryAsync(owner, accountId, "Comunicação");
        var internet = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "Internet");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito automático", Kind = 6 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 31, DueDay = 10 });
        return new Budget(accountId, owner, internet.Id, debit.Id, card.Id);
    }

    private static DateTime ThisMonth(int day)
    {
        var now = DateTime.UtcNow;
        return new DateTime(now.Year, now.Month, Math.Min(day, DateTime.DaysInMonth(now.Year, now.Month)), 12, 0, 0, DateTimeKind.Utc);
    }

    private static RegisterFinancialMovementInput Input(Budget b, string name, decimal value, DateTime date, bool repeat = true, string? pm = null)
        => new()
        {
            Date = date, Name = name, Value = value, SubCategoryId = Guid.Parse(b.Internet), PaymentMethodId = Guid.Parse(pm ?? b.Debit),
            StatusId = 1, RepeatMonthly = repeat,
        };

    private static async Task<List<FinancialMovementOutput>> MonthAsync(Budget b, DateTime month, string query = "")
    {
        var body = await b.Owner.GetStringAsync($"v1/account/{b.AccountId}/financial-movement?year={month.Year}&month={month.Month}{query}");
        using var document = JsonDocument.Parse(body);
        return JsonSerializer.Deserialize<List<FinancialMovementOutput>>(document.RootElement.GetProperty("data").GetProperty("items").GetRawText(),
            ComponentTestJson.Options)!;
    }

    /// <summary>How many months after this one a monthly recurrence fills: through December, and never less than the minimum.</summary>
    private static int MonthsCreatedAhead()
        => Math.Max(12 - ThisMonth(1).Month, Andor.Accounts.Domain.RecurringMovements.RecurringMovement.MonthsAhead);

    private Task<int> RunJobAsync()
        => new Andor.Accounts.Service.Jobs.RecurringMovementJob(
                Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<
                    Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(_factory.Services),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Andor.Accounts.Service.Jobs.RecurringMovementJob>.Instance)
            .RunAsync(CancellationToken.None);

    [Fact]
    public async Task RepeatMonthly_CreatesThePlannedMovementsThroughYearEnd_Idempotently()
    {
        var b = await CreateAsync();

        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement", Input(b, "MEO", 95, ThisMonth(8)), ComponentTestJson.Options, TestContext.Current.CancellationToken));
        created.IsRecurring.Should().BeTrue();

        var startMonth = ThisMonth(1);
        var expectedAhead = MonthsCreatedAhead();

        for (var i = 1; i <= expectedAhead; i++)
        {
            var next = (await MonthAsync(b, startMonth.AddMonths(i))).Should().ContainSingle().Subject;
            next.Name.Should().Be("MEO");
            next.StatusCode.Should().Be("planned");
            next.Origin.Should().Be("recurrence");
            next.Date.Day.Should().Be(Math.Min(8, DateTime.DaysInMonth(next.Date.Year, next.Date.Month)));
        }

        (await MonthAsync(b, startMonth.AddMonths(expectedAhead + 1))).Should().BeEmpty();
        (await RunJobAsync()).Should().Be(0);
        (await MonthAsync(b, startMonth.AddMonths(1))).Should().ContainSingle();
    }

    [Fact]
    public async Task Day31_LandsOnTheLastDay()
    {
        var b = await CreateAsync();
        var start = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 12, 0, 0, DateTimeKind.Utc);
        var lastDay = start.AddDays(DateTime.DaysInMonth(start.Year, start.Month) - 1);

        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", Input(b, "ALUGUEL", 900, lastDay),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        for (var i = 1; i <= 3; i++)
        {
            var month = start.AddMonths(i);
            (await MonthAsync(b, month)).Single().Date.Day.Should().Be(Math.Min(lastDay.Day, DateTime.DaysInMonth(month.Year, month.Month)));
        }
    }

    [Fact]
    public async Task CardRecurrence_EachMonthHasItsOwnInvoice_AndIsPlanned()
    {
        var b = await CreateAsync();

        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", Input(b, "NETFLIX", 12, ThisMonth(5), pm: b.Card),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var next = (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Single();
        next.StatusCode.Should().Be("planned");
        next.Invoice!.Month.Should().Be(next.Date.Month);
        next.Invoice.Year.Should().Be(next.Date.Year);
    }

    [Fact]
    public async Task EditOnlyThis_VersusThisAndTheNext()
    {
        var b = await CreateAsync();
        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement", Input(b, "MEO", 95, ThisMonth(8)), ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var url = $"v1/account/{b.AccountId}/financial-movement/{created.Id}";

        (await b.Owner.PutAsJsonAsync(url, Input(b, "MEO", 100, ThisMonth(8), repeat: true) with { RepeatMonthly = null },
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Single().Value.Should().Be(95);

        (await b.Owner.PutAsJsonAsync(url, Input(b, "MEO", 110, ThisMonth(9)) with { RepeatMonthly = null, ApplyToFuture = true },
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        for (var i = 1; i <= 3; i++)
        {
            var next = (await MonthAsync(b, ThisMonth(1).AddMonths(i))).Single();
            next.Value.Should().Be(110);
            next.Date.Day.Should().Be(Math.Min(9, DateTime.DaysInMonth(next.Date.Year, next.Date.Month)));
        }

        var recurrenceId = (await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync(url, TestContext.Current.CancellationToken))).IsRecurring.Should().BeTrue();
    }

    [Fact]
    public async Task SwitchOff_StopsAndRemovesTheFuturePlanned_KeepingEditedOnes()
    {
        var b = await CreateAsync();
        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement", Input(b, "MEO", 95, ThisMonth(8)), ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var third = (await MonthAsync(b, ThisMonth(1).AddMonths(3))).Single();
        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{third.Id}",
            Input(b, "MEO", 120, third.Date) with { RepeatMonthly = null, StatusId = 2 }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var stopped = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{created.Id}", Input(b, "MEO", 95, ThisMonth(8), repeat: false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));

        stopped.IsRecurring.Should().BeFalse();
        (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Should().BeEmpty();
        (await MonthAsync(b, ThisMonth(1).AddMonths(2))).Should().BeEmpty();
        (await MonthAsync(b, ThisMonth(1).AddMonths(3))).Should().ContainSingle().Which.Value.Should().Be(120);
        (await RunJobAsync()).Should().Be(0);
    }

    [Fact]
    public async Task GetAndDelete_TheRecurrence()
    {
        var b = await CreateAsync();
        _ = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement", Input(b, "MEO", 95, ThisMonth(8)), ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var next = (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Single();
        var recurrenceId = await RecurrenceIdAsync(next.Id);

        var recurrence = await ReadAsync<RecurringMovementOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/recurring-movement/{recurrenceId}", TestContext.Current.CancellationToken));
        recurrence.IsActive.Should().BeTrue();
        recurrence.DayOfMonth.Should().Be(8);

        var deleted = await ReadAsync<RecurringMovementOutput>(await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/recurring-movement/{recurrenceId}", TestContext.Current.CancellationToken));
        deleted.IsActive.Should().BeFalse();
        (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Should().BeEmpty();
        (await b.Owner.GetAsync($"v1/account/{b.AccountId}/recurring-movement/{Guid.NewGuid()}", TestContext.Current.CancellationToken)).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeletingTheSubCategory_StopsTheRecurrence_AndNoMonthComesBack()
    {
        var ct = TestContext.Current.CancellationToken;
        var b = await CreateAsync();
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", Input(b, "MEO", 95, ThisMonth(8)),
            ComponentTestJson.Options, ct)).EnsureSuccessStatusCode();
        // the original movement and every planned one: a movement left would keep the subcategory in use
        var ahead = MonthsCreatedAhead();
        for (var i = 0; i <= ahead; i++)
        {
            var movement = (await MonthAsync(b, ThisMonth(1).AddMonths(i))).Single();
            (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{movement.Id}", ct)).EnsureSuccessStatusCode();
        }

        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/sub-category/{b.Internet}?discardTrashed=true", ct)).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        (await PurgeAsync()).Should().Be(ahead + 1);
        (await RunJobAsync()).Should().Be(0);
        (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Should().BeEmpty();
        (await MonthAsync(b, ThisMonth(1).AddMonths(1), "&audit=deleted")).Should().BeEmpty();
    }

    [Fact]
    public async Task Purge_KeepsTheDeletedMonthOfAnActiveRecurrence_SoItIsNotCreatedAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        var b = await CreateAsync();
        var other = await CreateSubCategoryAsync(b.Owner, b.AccountId, (await CreateCategoryAsync(b.Owner, b.AccountId, "Casa")).Id, "Luz");
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", Input(b, "MEO", 95, ThisMonth(8)),
            ComponentTestJson.Options, ct)).EnsureSuccessStatusCode();
        var next = (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Single();
        var url = $"v1/account/{b.AccountId}/financial-movement/{next.Id}";
        // only this month is of another subcategory, which is deleted afterwards
        (await b.Owner.PutAsJsonAsync(url, Input(b, "MEO", 95, next.Date) with { SubCategoryId = Guid.Parse(other.Id), StatusId = 2, RepeatMonthly = null },
            ComponentTestJson.Options, ct)).EnsureSuccessStatusCode();
        (await b.Owner.DeleteAsync(url, ct)).EnsureSuccessStatusCode();
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/sub-category/{other.Id}?discardTrashed=true", ct)).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        (await PurgeAsync()).Should().Be(0);
        (await RunJobAsync()).Should().Be(0);
        (await MonthAsync(b, next.Date)).Should().BeEmpty();
        (await MonthAsync(b, next.Date, "&audit=deleted")).Should().BeEmpty();
        (await MonthAsync(b, next.Date.AddMonths(1))).Should().ContainSingle();
    }

    private Task<int> PurgeAsync()
        => new Andor.Accounts.Infrastructure.FinancialMovementPurgeJob(
                Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<
                    Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(_factory.Services),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Andor.Accounts.Infrastructure.FinancialMovementPurgeJob>.Instance)
            .PurgeAsync(DateTime.UtcNow, CancellationToken.None);

    private async Task<Guid> RecurrenceIdAsync(Guid movementId)
    {
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(_factory.Services);
        var context = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Andor.Accounts.Infrastructure.Context.AccountsContext>(scope.ServiceProvider);
        return context.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>()
            .Single(x => x.Id == Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.Load(movementId)).RecurrenceId!.Value;
    }

    [Fact]
    public async Task NameSuggestions_GroupByName_MostUsedFirst_WithTheLatestAsTemplate()
    {
        var b = await CreateAsync();
        foreach (var (name, value) in new[] { ("MEO", 95m), ("meo", 97m), ("MERCADONA", 40m), ("Padaria", 5m) })
        {
            (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", Input(b, name, value, ThisMonth(2), repeat: false),
                ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        var suggestions = await ReadAsync<List<NameSuggestionOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/name-suggestions?q=me", TestContext.Current.CancellationToken));

        suggestions.Select(s => s.Name.ToUpperInvariant()).Should().Equal("MEO", "MERCADONA");
        suggestions[0].Count.Should().Be(2);
        suggestions[0].Template.SubCategory!.Id.Should().Be(b.Internet);
        suggestions[0].Template.PaymentMethod.Id.Should().Be(b.Debit);
        (await ReadAsync<List<NameSuggestionOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/name-suggestions?q=", TestContext.Current.CancellationToken))).Should().BeEmpty();
    }

    [Fact]
    public async Task SplitMovement_EnableRepeatOnExisting_MaterializesFutureMonthsWithoutDuplicatingLines()
    {
        var ct = TestContext.Current.CancellationToken;
        var b = await CreateAsync();
        var home = await CreateCategoryAsync(b.Owner, b.AccountId, "Casa");
        var electricity = await CreateSubCategoryAsync(b.Owner, b.AccountId, home.Id, "Eletricidade");
        var gas = await CreateSubCategoryAsync(b.Owner, b.AccountId, home.Id, "Gás");

        var startDate = ThisMonth(10);
        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = startDate,
                Name = "GALP",
                Value = 191.49m,
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Lines =
                [
                    new MovementLineInput(Guid.Parse(electricity.Id), 163.98m),
                    new MovementLineInput(Guid.Parse(gas.Id), 27.51m),
                ],
            }, ComponentTestJson.Options, ct));

        var repeated = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{created.Id}",
            new ModifyFinancialMovementInput
            {
                Date = startDate,
                Name = "GALP",
                Value = 191.49m,
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Repeat = new MovementRepeatInput("month", 1, [], "day", null, null),
                Lines =
                [
                    new MovementLineInput(Guid.Parse(electricity.Id), 163.98m),
                    new MovementLineInput(Guid.Parse(gas.Id), 27.51m),
                ],
            }, ComponentTestJson.Options, ct));

        repeated.IsRecurring.Should().BeTrue();
        repeated.Split!.Lines.Should().HaveCount(2);

        var recId = await RecurrenceIdAsync(created.Id);
        var recurrence = await ReadAsync<RecurringMovementOutput>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/recurring-movement/{recId}", ct));
        recurrence.Lines.Should().HaveCount(2);

        var startMonth = ThisMonth(1);
        for (var i = 1; i <= 3; i++)
        {
            var next = (await MonthAsync(b, startMonth.AddMonths(i))).Should().ContainSingle().Subject;
            next.Name.Should().Be("GALP");
            next.Value.Should().Be(191.49m);
            next.StatusCode.Should().Be("planned");
            next.Split!.Lines.Should().HaveCount(2);
            next.Split.Lines.Select(l => l.Value).Should().Equal(163.98m, 27.51m);
        }

        var payments = await ReadAsync<BudgetPaymentsOutput>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{startDate.Year}/payments", ct));
        var elecSub = payments.SubCategories.Single(s => s.SubCategoryId == electricity.Id);
        var gasSub = payments.SubCategories.Single(s => s.SubCategoryId == gas.Id);
        elecSub.Series.Should().ContainSingle().Which.MonthlyAmount.Should().Be(163.98m);
        gasSub.Series.Should().ContainSingle().Which.MonthlyAmount.Should().Be(27.51m);
        elecSub.MonthlyAmount.Should().Be(163.98m);
        gasSub.MonthlyAmount.Should().Be(27.51m);
    }

    [Fact]
    public async Task SplitPayslip_EnableRepeatOnExisting_MaterializesSplitIncomeAndDeduction()
    {
        var ct = TestContext.Current.CancellationToken;
        var b = await CreateAsync();
        var incomeCat = await CreateCategoryAsync(b.Owner, b.AccountId, "Rendimentos", MovementType.MoneyDeposit);
        var salary = await CreateSubCategoryAsync(b.Owner, b.AccountId, incomeCat.Id, "Salário");
        var food = await CreateSubCategoryAsync(b.Owner, b.AccountId, incomeCat.Id, "Alimentação");
        var taxCat = await CreateCategoryAsync(b.Owner, b.AccountId, "Impostos");
        var irs = await CreateSubCategoryAsync(b.Owner, b.AccountId, taxCat.Id, "IRS");

        var startDate = ThisMonth(10);
        var main = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = startDate,
                Name = "KEENFINITY, S.A.",
                Value = 3800.50m,
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Lines =
                [
                    new MovementLineInput(Guid.Parse(salary.Id), 3690.00m),
                    new MovementLineInput(Guid.Parse(food.Id), 110.50m),
                ],
            }, ComponentTestJson.Options, ct));
        var deduction = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = startDate,
                Name = "I.R.S.",
                Value = 800.00m,
                SubCategoryId = Guid.Parse(irs.Id),
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
            }, ComponentTestJson.Options, ct));

        var payslipId = Guid.NewGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Andor.Accounts.Infrastructure.Context.AccountsContext>();
            var ids = new[]
            {
                Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.Load(main.Id),
                Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.Load(deduction.Id),
            };
            var rows = await db.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>()
                .Where(m => ids.Contains(m.Id)).ToListAsync(ct);
            foreach (var row in rows)
            {
                db.Entry(row).Property(nameof(row.PayslipId)).CurrentValue = payslipId;
            }

            await db.SaveChangesAsync(ct);
        }

        var repeated = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{main.Id}",
            new ModifyFinancialMovementInput
            {
                Date = startDate,
                Name = "KEENFINITY, S.A.",
                Value = 3800.50m,
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Repeat = new MovementRepeatInput("month", 1, [], "day", null, null),
                Lines =
                [
                    new MovementLineInput(Guid.Parse(salary.Id), 3690.00m),
                    new MovementLineInput(Guid.Parse(food.Id), 110.50m),
                ],
            }, ComponentTestJson.Options, ct));

        repeated.IsRecurring.Should().BeTrue();
        repeated.Split!.Lines.Should().HaveCount(2);

        var nextMonth = await MonthAsync(b, ThisMonth(1).AddMonths(1));
        var nextMain = nextMonth.Should().ContainSingle(m => m.Name == "KEENFINITY, S.A.").Subject;
        nextMain.Value.Should().Be(3800.50m);
        nextMain.Split!.Lines.Should().HaveCount(2);
        nextMain.Payslip!.Deductions.Should().ContainSingle(d => d.Name == "I.R.S." && d.Value == 800.00m);
    }

    [Fact]
    public async Task CashbackCredit_CannotRepeatDirectly_AndRepeatingParentPropagatesAndCleansUpCashback()
    {
        var ct = TestContext.Current.CancellationToken;
        var b = await CreateAsync();
        var debts = await CreateCategoryAsync(b.Owner, b.AccountId, "Dívidas");
        var financing = await CreateSubCategoryAsync(b.Owner, b.AccountId, debts.Id, "Financiamento");

        var startDate = ThisMonth(12);
        var purchase = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = startDate,
                Name = "COBR.EMPRÉST.",
                Value = 524.00m,
                SubCategoryId = Guid.Parse(financing.Id),
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Discount = new MovementDiscountInput(84.62m, "cashback", DateOnly.FromDateTime(startDate).AddDays(1)),
            }, ComponentTestJson.Options, ct));

        var creditId = Guid.Parse(purchase.Discount!.CreditMovementId!);

        // Cashback credit child cannot repeat directly
        var refusedRepeat = await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{creditId}",
            new ModifyFinancialMovementInput
            {
                Date = startDate.AddDays(1),
                Name = "COBR.EMPRÉST.",
                Value = 84.62m,
                SubCategoryId = Guid.Parse(financing.Id),
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Repeat = new MovementRepeatInput("month", 1, [], "day", null, null),
            }, ComponentTestJson.Options, ct);
        refusedRepeat.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Repeat the parent purchase -> future months get both expense and cashback credit child
        var repeated = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{purchase.Id}",
            new ModifyFinancialMovementInput
            {
                Date = startDate,
                Name = "COBR.EMPRÉST.",
                Value = 524.00m,
                SubCategoryId = Guid.Parse(financing.Id),
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Repeat = new MovementRepeatInput("month", 1, [], "day", null, null),
                Discount = new MovementDiscountInput(84.62m, "cashback", DateOnly.FromDateTime(startDate).AddDays(1)),
            }, ComponentTestJson.Options, ct));
        repeated.IsRecurring.Should().BeTrue();

        var nextMonthItems = await MonthAsync(b, ThisMonth(1).AddMonths(1));
        var nextParent = nextMonthItems.Should().ContainSingle(m => m.CashbackOf == null).Subject;
        var nextCredit = nextMonthItems.Should().ContainSingle(m => m.CashbackOf == nextParent.Id.ToString()).Subject;
        nextParent.Value.Should().Be(524.00m);
        nextParent.Discount!.Value.Should().Be(84.62m);
        nextCredit.Value.Should().Be(84.62m);
        nextCredit.Kind.Should().Be("income");
        nextCredit.Date.Date.Should().Be(nextParent.Date.Date.AddDays(1));

        // BudgetPaymentsService reflects net monthly amount (524 - 84.62 = 439.38)
        var payments = await ReadAsync<BudgetPaymentsOutput>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{startDate.Year}/payments", ct));
        var finSub = payments.SubCategories.Single(s => s.SubCategoryId == financing.Id);
        finSub.MonthlyAmount.Should().Be(439.38m);
        finSub.Totals[nextParent.Date.Month - 1].Should().Be(439.38m);

        // ApplyToFuture updates cashback on future occurrences
        (await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{purchase.Id}",
            new ModifyFinancialMovementInput
            {
                Date = startDate,
                Name = "COBR.EMPRÉST.",
                Value = 524.00m,
                SubCategoryId = Guid.Parse(financing.Id),
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                ApplyToFuture = true,
                Discount = new MovementDiscountInput(50.00m, "cashback", DateOnly.FromDateTime(startDate).AddDays(2)),
            }, ComponentTestJson.Options, ct)).EnsureSuccessStatusCode();

        var updatedNext = await MonthAsync(b, ThisMonth(1).AddMonths(1));
        updatedNext.Single(m => m.CashbackOf == nextParent.Id.ToString()).Value.Should().Be(50.00m);

        // Changing rule (ReplaceWithNewSeries) removes previous planned parents AND their cashback children (no orphans)
        (await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{purchase.Id}",
            new ModifyFinancialMovementInput
            {
                Date = startDate,
                Name = "COBR.EMPRÉST.",
                Value = 524.00m,
                SubCategoryId = Guid.Parse(financing.Id),
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Repeat = new MovementRepeatInput("month", 2, [], "day", null, null),
                Discount = new MovementDiscountInput(50.00m, "cashback", DateOnly.FromDateTime(startDate).AddDays(2)),
            }, ComponentTestJson.Options, ct)).EnsureSuccessStatusCode();

        (await MonthAsync(b, ThisMonth(1).AddMonths(1))).Should().BeEmpty("bi-monthly series skips next month and removed old cashback child");
        var inTwoMonths = await MonthAsync(b, ThisMonth(1).AddMonths(2));
        var twoMonthParent = inTwoMonths.Should().ContainSingle(m => m.CashbackOf == null).Subject;
        inTwoMonths.Should().ContainSingle(m => m.CashbackOf == twoMonthParent.Id.ToString()).Which.Value.Should().Be(50.00m);

        // Stopping recurrence removes unedited future planned parents AND their cashback credit children (no orphans)
        var recId = await RecurrenceIdAsync(purchase.Id);
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/recurring-movement/{recId}", ct)).EnsureSuccessStatusCode();
        (await MonthAsync(b, ThisMonth(1).AddMonths(2))).Should().BeEmpty();
    }

    [Fact]
    public async Task SplitRecurrenceWithCashback_NetsLargestLineInBudgetPayments_AndLogsWhenMaterializationFails()
    {
        var ct = TestContext.Current.CancellationToken;
        var b = await CreateAsync();
        var home = await CreateCategoryAsync(b.Owner, b.AccountId, "Casa");
        var power = await CreateSubCategoryAsync(b.Owner, b.AccountId, home.Id, "Eletricidade");
        var gas = await CreateSubCategoryAsync(b.Owner, b.AccountId, home.Id, "Gás");

        var startDate = ThisMonth(10);
        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = startDate,
                Name = "GALP CASHBACK",
                Value = 200m,
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Repeat = new MovementRepeatInput("month", 1, [], "day", null, null),
                Discount = new MovementDiscountInput(20m, "cashback", DateOnly.FromDateTime(startDate)),
                Lines =
                [
                    new MovementLineInput(Guid.Parse(power.Id), 150m),
                    new MovementLineInput(Guid.Parse(gas.Id), 50m),
                ],
            }, ComponentTestJson.Options, ct));

        var payments = await ReadAsync<BudgetPaymentsOutput>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{startDate.Year}/payments", ct));
        payments.SubCategories.Single(s => s.SubCategoryId == power.Id).MonthlyAmount.Should().Be(130m);
        payments.SubCategories.Single(s => s.SubCategoryId == gas.Id).MonthlyAmount.Should().Be(50m);

        // Corrupt a recurrence in DB (unknown subcategory) and run the job -> logs warning cleanly without throwing
        var recId = await RecurrenceIdAsync(created.Id);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Andor.Accounts.Infrastructure.Context.AccountsContext>();
            var rec = await db.Set<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>()
                .SingleAsync(r => r.Id == recId, ct);
            db.Entry(rec).Property(nameof(rec.SubCategoryId)).CurrentValue = Guid.NewGuid();
            db.Entry(rec).Property(nameof(rec.LinesJson)).CurrentValue = "[]";
            db.Entry(rec).Property(nameof(rec.StartDate)).CurrentValue = DateOnly.FromDateTime(startDate.AddMonths(-1));
            await db.SaveChangesAsync(ct);
        }

        (await RunJobAsync()).Should().Be(0);
    }
}
