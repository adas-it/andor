using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.Dashboard;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure;
using Andor.Accounts.Infrastructure.Context;
using Andor.Accounts.Infrastructure.Migrations;
using Andor.Accounts.RestApi;
using Andor.ComponentTests.Common;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Andor.Accounts.ComponentTests.AccountsTestApi;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Phase 2 (Reserve in the Budget): contract schema, GET /budget/{year}/payments, OpeningReserve &amp; CA-28,
/// permissions (CA-30/CA-48), locked months (CA-32), forecast neutrality (CA-50), 2-query guarantee, export, and migration.
/// </summary>
public sealed class BudgetPaymentsPhase2Tests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    private static PlanSnapshotInput UnlimitedPlan(long? historyMonths = null)
        => FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Limits.HistoryMonths] = historyMonths },
        };

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, UnlimitedPlan());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record BudgetFixture(
        Guid AccountId,
        HttpClient Owner,
        string Condo,
        string Water,
        string Salary,
        string Debit,
        string Card);

    private async Task<BudgetFixture> CreateFixtureAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync("EUR");
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var condo = await CreateSubCategoryAsync(owner, accountId, home.Id, "Condominium");
        var water = await CreateSubCategoryAsync(owner, accountId, home.Id, "Water");
        var earnings = await CreateCategoryAsync(owner, accountId, "Earnings", MovementType.MoneyDeposit);
        var salary = await CreateSubCategoryAsync(owner, accountId, earnings.Id, "Salary");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Checking", Kind = 6 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Credit Card", Kind = 3, ClosingDay = 25, DueDay = 5 });
        return new BudgetFixture(accountId, owner, condo.Id, water.Id, salary.Id, debit.Id, card.Id);
    }

    private static DateTime On(int year, int month, int day = 15)
        => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)), 12, 0, 0, DateTimeKind.Utc);

    private static async Task<FinancialMovementOutput> AddMovementAsync(
        BudgetFixture b,
        string name,
        decimal value,
        DateTime date,
        string? subCategoryId = null,
        int statusId = 2,
        MovementRepeatInput? repeat = null,
        string? paymentMethodId = null,
        MovementCardCreditInput? cardCredit = null)
    {
        var resp = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = date,
                Name = name,
                Value = value,
                SubCategoryId = Guid.Parse(subCategoryId ?? b.Condo),
                PaymentMethodId = Guid.Parse(paymentMethodId ?? b.Debit),
                StatusId = statusId,
                Repeat = repeat,
                CardCredit = cardCredit,
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        return await ReadAsync<FinancialMovementOutput>(resp);
    }

    private static async Task<BudgetPaymentsOutput> GetPaymentsAsync(HttpClient client, Guid accountId, int year)
        => await ReadAsync<BudgetPaymentsOutput>(await client.GetAsync(
            $"v1/account/{accountId}/budget/{year}/payments", TestContext.Current.CancellationToken));

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var code = doc.RootElement.GetProperty("errors")[0].GetProperty("code");
        return code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
    }

    private static string[] SortedKeys(JsonElement el)
        => el.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Contract_Phase2Schema_MatchesRepeatAndReserveJson()
    {
        var contractPath = Path.Combine(AppContext.BaseDirectory, "Contracts", "repeat-and-reserve.json");
        File.Exists(contractPath).Should().BeTrue();
        using var contract = JsonDocument.Parse(await File.ReadAllTextAsync(contractPath, TestContext.Current.CancellationToken));
        var calls = contract.RootElement.GetProperty("calls").EnumerateArray()
            .ToDictionary(c => c.GetProperty("id").GetString()!);

        var b = await CreateFixtureAsync();
        var nextYear = DateTime.UtcNow.Year + 1;

        // 1. budget-save (PUT with openingReserve)
        var saveCall = calls["budget-save"];
        var putResp = await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{nextYear}",
            new SaveAnnualBudgetInput
            {
                Version = 0,
                Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), 80m)],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var putDoc = JsonDocument.Parse(await putResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var putData = putDoc.RootElement.GetProperty("data");
        SortedKeys(putData).Should().Contain(SortedKeys(saveCall.GetProperty("responseData")));
        SortedKeys(putData.GetProperty("lines")[0]).Should().Contain(
            SortedKeys(saveCall.GetProperty("responseData").GetProperty("lines")[0]));
        putData.GetProperty("lines")[0].GetProperty("openingReserve").GetDecimal().Should().Be(80m);

        // 2. budget-get (GET with openingReserve)
        var getCall = calls["budget-get"];
        var getResp = await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}", TestContext.Current.CancellationToken);
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var getDoc = JsonDocument.Parse(await getResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var getData = getDoc.RootElement.GetProperty("data");
        SortedKeys(getData).Should().Contain(SortedKeys(getCall.GetProperty("responseData")));
        SortedKeys(getData.GetProperty("lines")[0]).Should().Contain(
            SortedKeys(getCall.GetProperty("responseData").GetProperty("lines")[0]));
        getData.GetProperty("lines")[0].GetProperty("openingReserve").GetDecimal().Should().Be(80m);

        // 3. budget-payments (GET /budget/{year}/payments)
        _ = await AddMovementAsync(b, "Condominium", 120m, On(nextYear, 3, 15), b.Condo, statusId: 2,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        var payCall = calls["budget-payments"];
        var payResp = await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}/payments", TestContext.Current.CancellationToken);
        payResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var payDoc = JsonDocument.Parse(await payResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var payData = payDoc.RootElement.GetProperty("data");
        var expectedPayData = payCall.GetProperty("responseData");

        SortedKeys(payData).Should().Equal(SortedKeys(expectedPayData));
        var actualSub = payData.GetProperty("subCategories")[0];
        var expectedSub = expectedPayData.GetProperty("subCategories")[0];
        SortedKeys(actualSub).Should().Equal(SortedKeys(expectedSub));

        var actualSeries = actualSub.GetProperty("series")[0];
        var expectedSeries = expectedSub.GetProperty("series")[0];
        SortedKeys(actualSeries).Should().Equal(SortedKeys(expectedSeries));
        SortedKeys(actualSeries.GetProperty("rule")).Should().Equal(SortedKeys(expectedSeries.GetProperty("rule")));

        var actualPayment = actualSub.GetProperty("payments")[0];
        var expectedPayment = expectedSub.GetProperty("payments")[0];
        SortedKeys(actualPayment).Should().Equal(SortedKeys(expectedPayment));
    }

    [Fact]
    public async Task CA25_ProjectedOccurrencesAreCalculatedWithoutCreatingMovements()
    {
        var b = await CreateFixtureAsync();
        var nextYear = DateTime.UtcNow.Year + 1;

        var created = await AddMovementAsync(b, "Condominium", 120m, On(nextYear, 3, 15), b.Condo, statusId: 2,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        var result = await GetPaymentsAsync(b.Owner, b.AccountId, nextYear);

        result.Year.Should().Be(nextYear);
        result.Currency.Should().Be("EUR");
        result.FirstOpenMonth.Should().Be(1);
        result.LockedMonths.Should().BeEmpty();

        var sub = result.SubCategories.Should().ContainSingle().Subject;
        sub.SubCategoryId.Should().Be(b.Condo);
        sub.MonthlyAmount.Should().Be(40m);
        sub.LongInterval.Should().BeTrue();
        sub.Totals.Should().Equal(0m, 0m, 120m, 0m, 0m, 120m, 0m, 0m, 120m, 0m, 0m, 120m);

        var series = sub.Series.Should().ContainSingle().Subject;
        series.RecurrenceId.Should().Be(created.Repeat!.RecurrenceId.ToString());
        series.NextMovementId.Should().Be(created.Id.ToString());
        series.MonthlyAmount.Should().Be(40m);
        series.LongInterval.Should().BeTrue();

        sub.Payments.Should().HaveCount(4);
        sub.Payments[0].Should().BeEquivalentTo(new
        {
            Date = $"{nextYear}-03-15",
            Status = "planned",
            MovementId = created.Id.ToString(),
            Value = 120m,
        });
        sub.Payments.Skip(1).Should().AllSatisfy(p =>
        {
            p.Status.Should().Be("projected");
            p.MovementId.Should().BeNull();
            p.Value.Should().Be(120m);
        });

        // Nothing was created in DB by reading /payments
        using var scope = _factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var count = await ctx.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>()
            .CountAsync(x => x.AccountId == Andor.Accounts.Domain.Accounts.ValueObjects.AccountId.Load(b.AccountId),
                TestContext.Current.CancellationToken);
        count.Should().Be(1);
    }

    [Fact]
    public async Task CA27_RealizedMovedDeletedNonRecurringSplitsCashbackAndStoppedSeries()
    {
        var b = await CreateFixtureAsync();
        var nextYear = DateTime.UtcNow.Year + 1;

        // Quarterly Condominium starting March (120)
        var march = await AddMovementAsync(b, "Condominium", 120m, On(nextYear, 3, 15), b.Condo, statusId: 2,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        // 1. Realize March with actual value 126.40 AND move it to April (only this one)
        var editResp = await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{march.Id}",
            new ModifyFinancialMovementInput
            {
                Date = On(nextYear, 4, 2),
                Name = "Condominium",
                Value = 126.40m,
                SubCategoryId = Guid.Parse(b.Condo),
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                ApplyToFuture = false,
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        editResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Non-recurring expense in Condominium in April (+20) -> counts in totals, NOT in payments/series
        _ = await AddMovementAsync(b, "Extra key", 20m, On(nextYear, 4, 10), b.Condo, statusId: 1);

        // 3. Refund credit on card in Condominium in April (-10) -> subtracts from totals
        _ = await AddMovementAsync(b, "Card refund", 10m, On(nextYear, 4, 20), b.Condo, statusId: 1,
            paymentMethodId: b.Card, cardCredit: new MovementCardCreditInput("refund"));

        // 4. Split movement across Condominium (15) and Water (25) in May
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = On(nextYear, 5, 10),
                Name = "Hardware store",
                Value = 40m,
                PaymentMethodId = Guid.Parse(b.Debit),
                StatusId = 1,
                Lines = [new MovementLineInput(Guid.Parse(b.Condo), 15m), new MovementLineInput(Guid.Parse(b.Water), 25m)],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        // 5. Stopped recurrence on Water (100 realized in Jan) -> still in payments & totals, NOT in series or monthlyAmount
        var stoppedWater = await AddMovementAsync(b, "Water", 100m, On(nextYear, 1, 15), b.Water, statusId: 1,
            repeat: new MovementRepeatInput("month", 2, [], "day", null, null));
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/recurring-movement/{stoppedWater.Repeat!.RecurrenceId}",
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        // 6. Income recurrence -> excluded completely (expenses only)
        _ = await AddMovementAsync(b, "Salary", 3000m, On(nextYear, 1, 5), b.Salary, statusId: 2,
            repeat: new MovementRepeatInput("month", 1, [], "day", null, null));

        // 7. Delete a single occurrence of a weekly series -> deleted occurrence does NOT come back as projected
        var deletedBill = await AddMovementAsync(b, "Cleaning", 50m, On(nextYear, 6, 15), b.Water, statusId: 2,
            repeat: new MovementRepeatInput("month", 6, [], "day", null, null));
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{deletedBill.Id}",
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var result = await GetPaymentsAsync(b.Owner, b.AccountId, nextYear);

        // Income excluded
        result.SubCategories.Should().NotContain(s => s.SubCategoryId == b.Salary);

        // Condominium checks
        var condo = result.SubCategories.Single(s => s.SubCategoryId == b.Condo);
        condo.Totals[2].Should().Be(0m, "March was moved to April and must not be re-projected in March");
        condo.Totals[3].Should().Be(126.40m + 20m - 10m, "realized 126.40 + non-recurring 20 - cashback 10");
        condo.Totals[4].Should().Be(15m, "split line for Condominium in May");
        condo.Totals[5].Should().Be(120m, "June projected");
        condo.Payments.Should().ContainSingle(p => p.Date == $"{nextYear}-04-02" && p.Status == "realized" && p.Value == 126.40m);
        condo.Payments.Should().NotContain(p => p.Name == "Extra key");
        condo.Payments.Should().NotContain(p => p.Date.StartsWith($"{nextYear}-03", StringComparison.Ordinal));

        // Water checks: stopped recurrence not in series/monthlyAmount, deleted June occurrence not projected
        var water = result.SubCategories.Single(s => s.SubCategoryId == b.Water);
        water.Series.Should().ContainSingle(s => s.Name == "Cleaning");
        water.Series.Should().NotContain(s => s.Name == "Water");
        water.Totals[0].Should().Be(100m, "stopped series existing movement still counts");
        water.Totals[4].Should().Be(25m, "split line for Water in May");
        water.Totals[5].Should().Be(0m, "deleted June occurrence does not come back as projected");
        water.Totals[11].Should().Be(50m, "December occurrence of Cleaning is still projected");
    }

    [Fact]
    public async Task CA28_OldClientPutPreservesOpeningReserve_ExplicitZeroClears_InvalidRejected()
    {
        var b = await CreateFixtureAsync();
        var nextYear = DateTime.UtcNow.Year + 1;

        // Save Condo with openingReserve = 80 and amounts = 40
        var save1 = await ReadAsync<AnnualBudgetOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/budget/{nextYear}",
            new SaveAnnualBudgetInput
            {
                Version = 0,
                Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), 80m)],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        save1.Lines.Single().OpeningReserve.Should().Be(80m);

        // Old client PUT without openingReserve property in JSON -> preserves 80
        var oldJson = $$"""
            {
              "version": 1,
              "lines": [
                { "subCategoryId": "{{b.Condo}}", "amounts": [50,50,50,50,50,50,50,50,50,50,50,50] }
              ]
            }
            """;
        var save2 = await ReadAsync<AnnualBudgetOutput>(await b.Owner.PutAsync(
            $"v1/account/{b.AccountId}/budget/{nextYear}",
            new StringContent(oldJson, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken));
        save2.Lines.Single().OpeningReserve.Should().Be(80m);
        save2.Lines.Single().Amounts[0].Should().Be(50m);

        // Old client PUT omitting Condo line completely -> preserves Condo with 12 zeros and openingReserve 80
        var save3 = await ReadAsync<AnnualBudgetOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/budget/{nextYear}",
            new SaveAnnualBudgetInput
            {
                Version = 2,
                Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Water), Enumerable.Repeat(30m, 12).ToArray())],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var preservedCondo = save3.Lines.Single(l => l.SubCategoryId == b.Condo);
        preservedCondo.OpeningReserve.Should().Be(80m);
        preservedCondo.Amounts.Should().AllBeEquivalentTo(0m);

        // Subcategory with ONLY openingReserve > 0 appears in GET /payments
        var payments = await GetPaymentsAsync(b.Owner, b.AccountId, nextYear);
        payments.SubCategories.Should().ContainSingle(s => s.SubCategoryId == b.Condo);

        // Explicit 0 with 12 zeros removes the line
        var save4 = await ReadAsync<AnnualBudgetOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/budget/{nextYear}",
            new SaveAnnualBudgetInput
            {
                Version = 3,
                Lines =
                [
                    new AnnualBudgetLineInput(Guid.Parse(b.Condo), new decimal[12], 0m),
                    new AnnualBudgetLineInput(Guid.Parse(b.Water), Enumerable.Repeat(30m, 12).ToArray(), 0m),
                ],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        save4.Lines.Should().NotContain(l => l.SubCategoryId == b.Condo);

        // Invalid openingReserve (-5 and 1.005) rejected with 16024
        foreach (var bad in new[] { -5m, 1.005m })
        {
            var badResp = await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{nextYear}",
                new SaveAnnualBudgetInput
                {
                    Version = 4,
                    Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), bad)],
                }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
            badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ErrorCodeAsync(badResp)).Should().Be(16_024);
        }
    }

    [Fact]
    public async Task CA30_And_CA48_PermissionsAndYearBounds()
    {
        var b = await CreateFixtureAsync();
        var nextYear = DateTime.UtcNow.Year + 1;

        var (editor, _) = await Api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Editor);
        var (viewer, _) = await Api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Viewer);
        var (_, outsider, _) = await Api.CreateBudgetAsync("EUR");

        // Owner, Editor, Viewer can GET /payments; Outsider gets 403/404
        (await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}/payments", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await editor.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}/payments", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}/payments", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await outsider.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}/payments", TestContext.Current.CancellationToken))
            .StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        // Viewer cannot PUT budget (403); Editor can
        var viewerPut = await viewer.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{nextYear}",
            new SaveAnnualBudgetInput { Version = 0, Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), 80m)] },
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        viewerPut.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var editorPut = await editor.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{nextYear}",
            new SaveAnnualBudgetInput { Version = 0, Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), 80m)] },
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        editorPut.StatusCode.Should().Be(HttpStatusCode.OK);

        // Year out of range -> 400 with 16025
        var badYear = await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{DateTime.UtcNow.Year + 6}/payments", TestContext.Current.CancellationToken);
        badYear.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(badYear)).Should().Be(16_025);

        // Member with BudgetsView but WITHOUT TransactionsView -> 403 on GET /payments (CA-30)
        using var admin = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Admin"));
        admin.SetTestScopes(AccountsPolicies.AdminScope);
        var roles = await ReadAsync<AccountRolesOutput>(
            await admin.GetAsync("v1/account-roles", TestContext.Current.CancellationToken));
        var viewerDefaults = roles.Roles.Single(r => r.Role == "viewer").Permissions;
        var withoutTx = viewerDefaults.Where(p => p != "transactions.view").ToArray();
        try
        {
            (await admin.PutAsJsonAsync("v1/account-roles/viewer",
                new UpdateAccountRoleInput(withoutTx), TestContext.Current.CancellationToken))
                .EnsureSuccessStatusCode();

            (await viewer.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}", TestContext.Current.CancellationToken))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await viewer.GetAsync($"v1/account/{b.AccountId}/budget/{nextYear}/payments", TestContext.Current.CancellationToken))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            (await admin.PutAsJsonAsync("v1/account-roles/viewer",
                new UpdateAccountRoleInput(viewerDefaults), TestContext.Current.CancellationToken))
                .EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task CA32_LockedMonthsAreZeroedAndOmittedFromPayments_OpeningReservePreserved()
    {
        try
        {
            var b = await CreateFixtureAsync();
            var lastYear = DateTime.UtcNow.Year - 1;

            _ = await AddMovementAsync(b, "Condominium", 120m, On(lastYear, 3, 15), b.Condo, statusId: 1,
                repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

            // Save with openingReserve=50 while unlocked
            (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{lastYear}",
                new SaveAnnualBudgetInput
                {
                    Version = 0,
                    Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), 50m)],
                }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

            // Apply 1-month history limit so all 12 months of lastYear are locked
            await _factory.PublishPlansAsync(4, UnlimitedPlan(historyMonths: 1));

            var budget = await ReadAsync<AnnualBudgetOutput>(await b.Owner.GetAsync(
                $"v1/account/{b.AccountId}/budget/{lastYear}", TestContext.Current.CancellationToken));
            budget.LockedMonths.Should().HaveCount(12);
            budget.Lines.Single().Amounts.Should().AllBeEquivalentTo(0m);
            budget.Lines.Single().OpeningReserve.Should().Be(50m, "OpeningReserve is year-level and never zeroed by locked months");

            var payments = await GetPaymentsAsync(b.Owner, b.AccountId, lastYear);
            payments.FirstOpenMonth.Should().Be(13);
            payments.LockedMonths.Should().HaveCount(12);
            var condo = payments.SubCategories.Single(s => s.SubCategoryId == b.Condo);
            condo.Totals.Should().AllBeEquivalentTo(0m);
            condo.Payments.Should().BeEmpty();
        }
        finally
        {
            await _factory.PublishPlansAsync(5, UnlimitedPlan(historyMonths: null));
        }
    }

    [Fact]
    public async Task CA50_ReserveBudgetAndOpeningReserveNeverAffectBalanceOrForecast()
    {
        var b = await CreateFixtureAsync();
        var year = DateTime.UtcNow.Year;
        var month = DateTime.UtcNow.Month;

        // Planned movement of 120 in current month
        _ = await AddMovementAsync(b, "Condominium", 120m, On(year, month, 15), b.Condo, statusId: 2);

        var before = await ReadAsync<DashboardOutput>(await b.Owner.GetAsync(
            $"v1/account/{b.AccountId}/dashboard?year={year}&month={month}", TestContext.Current.CancellationToken));

        // Save 40/month budget + 80 openingReserve
        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{year}",
            new SaveAnnualBudgetInput
            {
                Version = 0,
                Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), 80m)],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var after = await ReadAsync<DashboardOutput>(await b.Owner.GetAsync(
            $"v1/account/{b.AccountId}/dashboard?year={year}&month={month}", TestContext.Current.CancellationToken));

        after.Balance.Should().BeEquivalentTo(before.Balance);
    }

    [Fact]
    public async Task BudgetPaymentsQueries_ExecutesStrictlyTwoQueries_RegardlessOfSubCategoryCount()
    {
        var b = await CreateFixtureAsync();
        var nextYear = DateTime.UtcNow.Year + 1;
        var utilities = await CreateCategoryAsync(b.Owner, b.AccountId, "Utilities");

        // Create 5 subcategories with recurrences
        for (var i = 1; i <= 5; i++)
        {
            var sub = await CreateSubCategoryAsync(b.Owner, b.AccountId, utilities.Id, $"Bill {i}");
            _ = await AddMovementAsync(b, $"Bill {i}", 100m + i, On(nextYear, i, 10), sub.Id, statusId: 2,
                repeat: new MovementRepeatInput("month", 3, [], "day", null, null));
        }

        // Count EF Core query executions (CoreEventId.QueryExecutionPlanned) against a dedicated logger factory
        var counter = new QueryCountLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(counter).SetMinimumLevel(LogLevel.Debug));

        using var queryCache = new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var dbName = $"payments-query-count-{Guid.NewGuid()}";
        var options = new DbContextOptionsBuilder<AccountsContext>()
            .UseInMemoryDatabase(dbName)
            .UseLoggerFactory(loggerFactory)
            // own query cache: a query already planned by another test would not be counted
            .UseMemoryCache(queryCache)
            .Options;

        // Copy the created movements and recurrences into the counted context
        using (var scope = _factory.Services.CreateScope())
        {
            var source = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            var acctId = Andor.Accounts.Domain.Accounts.ValueObjects.AccountId.Load(b.AccountId);
            var recurrences = await source.Set<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>()
                .AsNoTracking()
                .Where(x => x.AccountId == b.AccountId)
                .ToListAsync(TestContext.Current.CancellationToken);

            await using var seed = new AccountsContext(options);
            seed.Set<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>().AddRange(recurrences);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        counter.Reset();
        await using var countedContext = new AccountsContext(options);
        var queries = new BudgetPaymentsQueries(countedContext);
        var data = await queries.GetDataAsync(b.AccountId, nextYear, TestContext.Current.CancellationToken);

        data.ActiveRecurrences.Should().HaveCount(5);
        counter.QueryCount.Should().Be(2, "BudgetPaymentsQueries must run strictly 2 queries (movements + active recurrences), never N+1");
    }

    [Fact]
    public async Task AccountExporter_IncludesJaGuardadoColumnWithOpeningReserve()
    {
        var b = await CreateFixtureAsync();
        var nextYear = DateTime.UtcNow.Year + 1;

        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{nextYear}",
            new SaveAnnualBudgetInput
            {
                Version = 0,
                Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Condo), Enumerable.Repeat(40m, 12).ToArray(), 125.50m)],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var exporter = scope.ServiceProvider.GetRequiredService<IAccountExporter>();
        var bytes = await exporter.ExportAsync(b.AccountId, TestContext.Current.CancellationToken);

        using var ms = new MemoryStream(bytes);
        using var book = new XLWorkbook(ms);
        var sheet = book.Worksheet("Orçamentos");

        sheet.Cell(1, 15).GetString().Should().Be("Já guardado");
        sheet.Cell(2, 1).GetValue<int>().Should().Be(nextYear);
        sheet.Cell(2, 2).GetString().Should().Be("Condominium");
        sheet.Cell(2, 15).GetValue<decimal>().Should().Be(125.50m);
    }

    [Fact]
    public void Migration_AddAnnualBudgetLineOpeningReserve_IsPurelyAdditiveWithDefaultZero()
    {
        var migration = new AddAnnualBudgetLineOpeningReserve();

        var op = migration.UpOperations.Should().ContainSingle()
            .Which.Should().BeOfType<AddColumnOperation>().Subject;
        op.Schema.Should().Be("Accounts");
        op.Table.Should().Be("AnnualBudgetLine");
        op.Name.Should().Be("OpeningReserve");
        op.ColumnType.Should().Be("decimal(18,2)");
        op.Precision.Should().Be(18);
        op.Scale.Should().Be(2);
        op.IsNullable.Should().BeFalse();
        op.DefaultValue.Should().Be(0m);

        var downOp = migration.DownOperations.Should().ContainSingle()
            .Which.Should().BeOfType<DropColumnOperation>().Subject;
        downOp.Schema.Should().Be("Accounts");
        downOp.Table.Should().Be("AnnualBudgetLine");
        downOp.Name.Should().Be("OpeningReserve");
    }

    private sealed class QueryCountLoggerProvider : ILoggerProvider
    {
        public int QueryCount { get; private set; }
        public void Reset() => QueryCount = 0;
        public ILogger CreateLogger(string categoryName) => new QueryCountLogger(this);
        public void Dispose() { }

        private sealed class QueryCountLogger(QueryCountLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (eventId.Id == CoreEventId.QueryExecutionPlanned.Id)
                {
                    owner.QueryCount++;
                }
            }
        }
    }
}
