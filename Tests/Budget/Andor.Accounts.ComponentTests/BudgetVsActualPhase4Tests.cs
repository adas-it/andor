using System.ComponentModel;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.Dashboard;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.RestApi.Mcp;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Phase 4 (Budget x Actual + Dashboard): CA-41, CA-42, CA-43, CA-48, contract schema validation against
/// <c>Contracts/repeat-and-reserve.json</c>, BudgetRules with fromSaved, and Assistant/MCP tool descriptions.
/// </summary>
public sealed class BudgetVsActualPhase4Tests : IAsyncLifetime
{
    private static readonly int LastYear = DateTime.UtcNow.Year - 1;
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    private static PlanSnapshotInput UnlimitedPlan(long? historyMonths = null)
        => FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Limits.HistoryMonths] = historyMonths },
        };

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, UnlimitedPlan());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Fixture(
        Guid AccountId,
        HttpClient Owner,
        string HomeCategoryId,
        string Condo,
        string UtilitiesCategoryId,
        string Water,
        string GroceriesCategoryId,
        string Groceries,
        string Salary,
        string Debit);

    private async Task<Fixture> CreateFixtureAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync("EUR");
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var condo = await CreateSubCategoryAsync(owner, accountId, home.Id, "Condominium");
        var utilities = await CreateCategoryAsync(owner, accountId, "Utilities");
        var water = await CreateSubCategoryAsync(owner, accountId, utilities.Id, "Water");
        var food = await CreateCategoryAsync(owner, accountId, "Food");
        var groceries = await CreateSubCategoryAsync(owner, accountId, food.Id, "Groceries");
        var earnings = await CreateCategoryAsync(owner, accountId, "Earnings", MovementType.MoneyDeposit);
        var salary = await CreateSubCategoryAsync(owner, accountId, earnings.Id, "Salary");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Checking", Kind = 6 });
        return new Fixture(accountId, owner, home.Id, condo.Id, utilities.Id, water.Id, food.Id, groceries.Id, salary.Id, debit.Id);
    }

    private static DateTime On(int year, int month, int day = 15)
        => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)), 12, 0, 0, DateTimeKind.Utc);

    private static async Task<FinancialMovementOutput> AddMovementAsync(
        Fixture f,
        string name,
        string subCategoryId,
        decimal value,
        DateTime date,
        int statusId = 1,
        MovementRepeatInput? repeat = null)
    {
        var resp = await f.Owner.PostAsJsonAsync($"v1/account/{f.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = date,
                Name = name,
                Value = value,
                SubCategoryId = Guid.Parse(subCategoryId),
                PaymentMethodId = Guid.Parse(f.Debit),
                StatusId = statusId,
                Repeat = repeat,
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        return await ReadAsync<FinancialMovementOutput>(resp);
    }

    private static async Task SaveBudgetAsync(Fixture f, int year, int version, params AnnualBudgetLineInput[] lines)
    {
        var resp = await f.Owner.PutAsJsonAsync($"v1/account/{f.AccountId}/budget/{year}",
            new SaveAnnualBudgetInput { Version = version, Lines = [.. lines] },
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        resp.EnsureSuccessStatusCode();
    }

    private static async Task<BudgetVsActualOutput> GetVsActualAsync(HttpClient client, Guid accountId, int year)
        => await ReadAsync<BudgetVsActualOutput>(await client.GetAsync(
            $"v1/account/{accountId}/budget/{year}/vs-actual", TestContext.Current.CancellationToken));

    private static async Task<DashboardOutput> GetDashboardAsync(HttpClient client, Guid accountId, int year, int month)
        => await ReadAsync<DashboardOutput>(await client.GetAsync(
            $"v1/account/{accountId}/dashboard?year={year}&month={month}", TestContext.Current.CancellationToken));

    private static BudgetVsActualSubCategoryOutput Sub(BudgetVsActualOutput output, string subId)
        => output.Sections.SelectMany(s => s.Categories).SelectMany(c => c.SubCategories).Single(s => s.Id == subId);

    private static string[] SortedKeys(JsonElement el)
        => el.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray();

    // ==============================|| UNIT: BudgetRules ||============================== //

    [Fact]
    public void BudgetRules_ComparesAgainstPlannedPlusFromSaved()
    {
        // CA-41: 40 planned + 80 fromSaved = 120 available
        BudgetRules.Expense(40m, 120m, 80m).Should().Be(BudgetStatus.Within);
        BudgetRules.IsOver(40m, 120m, 80m).Should().BeFalse();
        BudgetRules.UsageRatio(40m, 120m, 80m).Should().Be(1m);

        // CA-41: 126.40 actual vs 120 available -> slightly over (105.33%)
        BudgetRules.Expense(40m, 126.40m, 80m).Should().Be(BudgetStatus.Slightly);
        BudgetRules.IsOver(40m, 126.40m, 80m).Should().BeTrue();
        BudgetRules.UsageRatio(40m, 126.40m, 80m).Should().BeApproximately(126.40m / 120m, 0.0001m);

        // CA-41: nothing saved before -> 120 actual vs 40 available -> over
        BudgetRules.Expense(40m, 120m, 0m).Should().Be(BudgetStatus.Over);
        BudgetRules.IsOver(40m, 120m, 0m).Should().BeTrue();
        BudgetRules.UsageRatio(40m, 120m, 0m).Should().Be(3m);

        // Opening reserve covers spending when planned is 0
        BudgetRules.Expense(0m, 80m, 80m).Should().Be(BudgetStatus.Within);
        BudgetRules.IsOver(0m, 80m, 80m).Should().BeFalse();
        BudgetRules.UsageRatio(0m, 80m, 80m).Should().Be(1m);
    }

    // ==============================|| CONTRACT SCHEMA (Phase 4) ||============================== //

    [Fact]
    public async Task Contract_Phase4Schema_MatchesRepeatAndReserveJson()
    {
        var contractPath = Path.Combine(AppContext.BaseDirectory, "Contracts", "repeat-and-reserve.json");
        using var contractDoc = JsonDocument.Parse(await File.ReadAllTextAsync(contractPath, TestContext.Current.CancellationToken));
        var calls = contractDoc.RootElement.GetProperty("calls").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);

        var f = await CreateFixtureAsync();
        await SaveBudgetAsync(f, LastYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Condo), Enumerable.Repeat(40m, 12).ToArray(), 0m));

        _ = await AddMovementAsync(f, "Condominium", f.Condo, 120m, On(LastYear, 3, 15), statusId: 1,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        // 1. budget-vs-actual
        var vsActualResp = await f.Owner.GetAsync(
            $"v1/account/{f.AccountId}/budget/{LastYear}/vs-actual", TestContext.Current.CancellationToken);
        vsActualResp.EnsureSuccessStatusCode();
        using var vsActualDoc = JsonDocument.Parse(await vsActualResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var vsActualData = vsActualDoc.RootElement.GetProperty("data");
        var vsActualExpected = calls["budget-vs-actual"].GetProperty("responseData");

        foreach (var key in SortedKeys(vsActualExpected))
        {
            vsActualData.TryGetProperty(key, out _).Should().BeTrue($"budget-vs-actual responseData must contain '{key}'");
        }

        var sectionActual = vsActualData.GetProperty("sections")[0];
        var sectionExpected = vsActualExpected.GetProperty("sections")[0];
        foreach (var key in SortedKeys(sectionExpected))
        {
            sectionActual.TryGetProperty(key, out _).Should().BeTrue($"section must contain '{key}'");
        }

        var catActual = sectionActual.GetProperty("categories")[0];
        var catExpected = sectionExpected.GetProperty("categories")[0];
        foreach (var key in SortedKeys(catExpected))
        {
            catActual.TryGetProperty(key, out _).Should().BeTrue($"category must contain '{key}'");
        }

        var subActual = catActual.GetProperty("subCategories")[0];
        var subExpected = catExpected.GetProperty("subCategories")[0];
        foreach (var key in SortedKeys(subExpected))
        {
            subActual.TryGetProperty(key, out _).Should().BeTrue($"subCategory must contain '{key}'");
        }

        subActual.GetProperty("openingReserve").GetDecimal().Should().Be(0m);
        subActual.GetProperty("fromSaved")[0].GetDecimal().Should().Be(0m);
        subActual.GetProperty("fromSaved")[1].GetDecimal().Should().Be(0m);
        subActual.GetProperty("fromSaved")[2].GetDecimal().Should().Be(80m);

        // 2. dashboard-budget
        var dashResp = await f.Owner.GetAsync(
            $"v1/account/{f.AccountId}/dashboard?year={LastYear}&month=3", TestContext.Current.CancellationToken);
        dashResp.EnsureSuccessStatusCode();
        using var dashDoc = JsonDocument.Parse(await dashResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var dashBudget = dashDoc.RootElement.GetProperty("data").GetProperty("budget");
        var dashBudgetExpected = calls["dashboard-budget"].GetProperty("responseData").GetProperty("budget");

        foreach (var key in SortedKeys(dashBudgetExpected))
        {
            dashBudget.TryGetProperty(key, out _).Should().BeTrue($"dashboard budget must contain '{key}'");
        }

        var topActual = dashBudget.GetProperty("top")[0];
        var topExpected = dashBudgetExpected.GetProperty("top")[0];
        foreach (var key in SortedKeys(topExpected))
        {
            topActual.TryGetProperty(key, out _).Should().BeTrue($"dashboard budget.top[] must contain '{key}'");
        }

        dashBudget.GetProperty("planned").GetDecimal().Should().Be(40m);
        dashBudget.GetProperty("actual").GetDecimal().Should().Be(120m);
        dashBudget.GetProperty("fromSaved").GetDecimal().Should().Be(80m);
        dashBudget.GetProperty("overCount").GetInt32().Should().Be(0);
        topActual.GetProperty("fromSaved").GetDecimal().Should().Be(80m);
    }

    // ==============================|| CA-41 ||============================== //

    [Fact]
    public async Task CA41_BillMonthIsWithinBudgetWhenCoveredByReserve_AndOverByDifferenceOtherwise()
    {
        var f = await CreateFixtureAsync();
        await SaveBudgetAsync(f, LastYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Condo), Enumerable.Repeat(40m, 12).ToArray(), 0m),
            new AnnualBudgetLineInput(Guid.Parse(f.Water), [0, 0, 40, 40, 40, 40, 40, 40, 40, 40, 40, 40], 0m));

        // Condo: 40/mo, 0 in Jan & Feb, 120 in Mar -> fromSaved[2] = 80 (within)
        _ = await AddMovementAsync(f, "Condominium", f.Condo, 120m, On(LastYear, 3, 15), statusId: 1,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        // Water: nothing saved before (0 in Jan & Feb, 40 in Mar), 120 in Mar -> fromSaved[2] = 0 (over by 80)
        _ = await AddMovementAsync(f, "Water", f.Water, 120m, On(LastYear, 3, 15), statusId: 1,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        var vs = await GetVsActualAsync(f.Owner, f.AccountId, LastYear);

        var condo = Sub(vs, f.Condo);
        condo.Planned[2].Should().Be(40m);
        condo.Actual[2].Should().Be(120m);
        condo.OpeningReserve.Should().Be(0m);
        condo.FromSaved[0].Should().Be(0m);
        condo.FromSaved[1].Should().Be(0m);
        condo.FromSaved[2].Should().Be(80m);
        BudgetRules.IsOver(condo.Planned[2]!.Value, condo.Actual[2]!.Value, condo.FromSaved[2]!.Value).Should().BeFalse();

        var water = Sub(vs, f.Water);
        water.Planned[2].Should().Be(40m);
        water.Actual[2].Should().Be(120m);
        water.FromSaved[2].Should().Be(0m);
        BudgetRules.IsOver(water.Planned[2]!.Value, water.Actual[2]!.Value, water.FromSaved[2]!.Value).Should().BeTrue();
        (water.Actual[2]!.Value - (water.Planned[2]!.Value + water.FromSaved[2]!.Value)).Should().Be(80m);

        // Add 6.40 extra to Condo in March -> actual 126.40, fromSaved still 80 -> over by 6.40
        _ = await AddMovementAsync(f, "Condo extra", f.Condo, 6.40m, On(LastYear, 3, 20), statusId: 1);
        var vsExtra = await GetVsActualAsync(f.Owner, f.AccountId, LastYear);
        var condoExtra = Sub(vsExtra, f.Condo);
        condoExtra.Actual[2].Should().Be(126.40m);
        condoExtra.FromSaved[2].Should().Be(80m);
        BudgetRules.IsOver(condoExtra.Planned[2]!.Value, condoExtra.Actual[2]!.Value, condoExtra.FromSaved[2]!.Value).Should().BeTrue();
        (condoExtra.Actual[2]!.Value - (condoExtra.Planned[2]!.Value + condoExtra.FromSaved[2]!.Value)).Should().Be(6.40m);
    }

    [Fact]
    public async Task OpeningReserveWithoutLongInterval_ComputesFromSaved_AndKeepsZeroLine()
    {
        var f = await CreateFixtureAsync();
        await SaveBudgetAsync(f, LastYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Condo), Enumerable.Repeat(40m, 12).ToArray(), 80m),
            new AnnualBudgetLineInput(Guid.Parse(f.Water), new decimal[12], 50m));

        // No recurrence at all, but openingReserve = 80 covers Jan bill of 120 (planned 40 + fromSaved 80 = 120)
        _ = await AddMovementAsync(f, "Condo Jan", f.Condo, 120m, On(LastYear, 1, 10), statusId: 1);

        var vs = await GetVsActualAsync(f.Owner, f.AccountId, LastYear);

        var condo = Sub(vs, f.Condo);
        condo.OpeningReserve.Should().Be(80m);
        condo.FromSaved[0].Should().Be(80m);
        BudgetRules.IsOver(condo.Planned[0]!.Value, condo.Actual[0]!.Value, condo.FromSaved[0]!.Value).Should().BeFalse();

        // Year total to Jan: planned 40, actual 120, opening 80 -> FromOpening = 80
        ReserveCalculator.FromOpening(condo.OpeningReserve, condo.Planned[0]!.Value, condo.Actual[0]!.Value).Should().Be(80m);

        var water = Sub(vs, f.Water);
        water.OpeningReserve.Should().Be(50m);
        water.FromSaved[0].Should().Be(0m);
    }

    // ==============================|| CA-42 ||============================== //

    [Fact]
    public async Task CA42_DashboardBudgetBlock_UsesPlannedPlusFromSavedForOverCountAndRanking()
    {
        var f = await CreateFixtureAsync();
        await SaveBudgetAsync(f, LastYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Condo), Enumerable.Repeat(40m, 12).ToArray(), 0m),
            new AnnualBudgetLineInput(Guid.Parse(f.Water), Enumerable.Repeat(50m, 12).ToArray(), 0m));

        // Home/Condo: quarterly 120 in Mar -> planned 40, actual 120, fromSaved 80 -> ratio 1.0, NOT over
        _ = await AddMovementAsync(f, "Condominium", f.Condo, 120m, On(LastYear, 3, 15), statusId: 1,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        // Utilities/Water: non-reserve, planned 50, actual 100 -> fromSaved 0 -> ratio 2.0, OVER
        _ = await AddMovementAsync(f, "Water bill", f.Water, 100m, On(LastYear, 3, 10), statusId: 1);

        var dash = await GetDashboardAsync(f.Owner, f.AccountId, LastYear, 3);

        dash.Budget.Should().NotBeNull();
        dash.Budget!.Planned.Should().Be(90m);
        dash.Budget.Actual.Should().Be(220m);
        dash.Budget.FromSaved.Should().Be(80m);
        dash.Budget.OverCount.Should().Be(1);

        // Utilities (ratio 2.0) ranks ahead of Home (ratio 120 / (40 + 80) = 1.0)
        dash.Budget.Top.Should().HaveCount(2);
        dash.Budget.Top[0].CategoryId.Should().Be(f.UtilitiesCategoryId);
        dash.Budget.Top[0].FromSaved.Should().Be(0m);
        dash.Budget.Top[1].CategoryId.Should().Be(f.HomeCategoryId);
        dash.Budget.Top[1].Planned.Should().Be(40m);
        dash.Budget.Top[1].Actual.Should().Be(120m);
        dash.Budget.Top[1].FromSaved.Should().Be(80m);
    }

    // ==============================|| CA-43 ||============================== //

    [Fact]
    public async Task CA43_NonReserveSubCategoryWithLeftoverInJan_IsStillOverBudgetInFeb()
    {
        var f = await CreateFixtureAsync();
        await SaveBudgetAsync(f, LastYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Groceries), Enumerable.Repeat(300m, 12).ToArray(), 0m),
            new AnnualBudgetLineInput(Guid.Parse(f.Water), Enumerable.Repeat(100m, 12).ToArray(), 0m));

        // Groceries (no recurrence): 200 in Jan (100 left), 400 in Feb (100 over)
        _ = await AddMovementAsync(f, "Market Jan", f.Groceries, 200m, On(LastYear, 1, 10), statusId: 1);
        _ = await AddMovementAsync(f, "Market Feb", f.Groceries, 400m, On(LastYear, 2, 10), statusId: 1);

        // Water (monthly recurrence, NOT long interval): 50 in Jan (50 left), 150 in Feb (50 over)
        _ = await AddMovementAsync(f, "Water Jan", f.Water, 50m, On(LastYear, 1, 10), statusId: 1,
            repeat: new MovementRepeatInput("month", 1, [], "day", null, null));
        _ = await AddMovementAsync(f, "Water Feb", f.Water, 150m, On(LastYear, 2, 10), statusId: 1);

        var vs = await GetVsActualAsync(f.Owner, f.AccountId, LastYear);

        var groceries = Sub(vs, f.Groceries);
        groceries.OpeningReserve.Should().Be(0m);
        groceries.FromSaved[0].Should().Be(0m);
        groceries.FromSaved[1].Should().Be(0m);
        BudgetRules.IsOver(groceries.Planned[1]!.Value, groceries.Actual[1]!.Value, groceries.FromSaved[1]!.Value).Should().BeTrue();

        var water = Sub(vs, f.Water);
        water.FromSaved[1].Should().Be(0m);
        BudgetRules.IsOver(water.Planned[1]!.Value, water.Actual[1]!.Value, water.FromSaved[1]!.Value).Should().BeTrue();

        var dashFeb = await GetDashboardAsync(f.Owner, f.AccountId, LastYear, 2);
        dashFeb.Budget!.FromSaved.Should().Be(0m);
        dashFeb.Budget.OverCount.Should().Be(2);
    }

    // ==============================|| FUTURE & LOCKED MONTHS ||============================== //

    [Fact]
    public async Task FutureAndLockedMonths_HaveNullFromSaved_AndLockedMonthsDoNotAccumulateReserve()
    {
        var f = await CreateFixtureAsync();
        var currentYear = DateTime.UtcNow.Year;
        var currentMonth = DateTime.UtcNow.Month;

        // Current year: future months must be null
        await SaveBudgetAsync(f, currentYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Condo), Enumerable.Repeat(40m, 12).ToArray(), 0m));
        _ = await AddMovementAsync(f, "Condominium", f.Condo, 120m, On(currentYear, currentMonth, 1), statusId: 1,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        var vsCurrent = await GetVsActualAsync(f.Owner, f.AccountId, currentYear);
        var condoCurrent = Sub(vsCurrent, f.Condo);
        if (currentMonth < 12)
        {
            condoCurrent.FromSaved[currentMonth].Should().BeNull("future months have null fromSaved");
        }

        // Last year with historyMonths = 2: locked months are null and contribute 0 to reserve
        await SaveBudgetAsync(f, LastYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Water), Enumerable.Repeat(40m, 12).ToArray(), 0m));
        _ = await AddMovementAsync(f, "Water", f.Water, 120m, On(LastYear, 12, 15), statusId: 1,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        await _factory.PublishPlansAsync(2, UnlimitedPlan(historyMonths: 2));
        var vsLocked = await GetVsActualAsync(f.Owner, f.AccountId, LastYear);
        var window = HistoryWindow.Of(2, DateOnly.FromDateTime(DateTime.UtcNow));
        var lockedMonths = window.LockedMonths(LastYear);
        lockedMonths.Should().NotBeEmpty();

        var waterLocked = Sub(vsLocked, f.Water);
        foreach (var m in lockedMonths)
        {
            waterLocked.FromSaved[m - 1].Should().BeNull("locked months must have null fromSaved");
        }
    }

    // ==============================|| CA-48 PERMISSIONS ||============================== //

    [Fact]
    public async Task CA48_Permissions_OwnerEditorViewerReadFromSaved_OutsiderForbidden()
    {
        var f = await CreateFixtureAsync();
        await SaveBudgetAsync(f, LastYear, 0,
            new AnnualBudgetLineInput(Guid.Parse(f.Condo), Enumerable.Repeat(40m, 12).ToArray(), 0m));
        _ = await AddMovementAsync(f, "Condominium", f.Condo, 120m, On(LastYear, 3, 15), statusId: 1,
            repeat: new MovementRepeatInput("month", 3, [], "day", null, null));

        var (editor, _) = await Api.AddMemberAsync(f.Owner, f.AccountId, PermissionType.Editor);
        var (viewer, _) = await Api.AddMemberAsync(f.Owner, f.AccountId, PermissionType.Viewer);
        var (_, outsider, _) = await Api.CreateBudgetAsync("EUR");

        foreach (var member in new[] { f.Owner, editor, viewer })
        {
            var vs = await GetVsActualAsync(member, f.AccountId, LastYear);
            Sub(vs, f.Condo).FromSaved[2].Should().Be(80m);

            var dash = await GetDashboardAsync(member, f.AccountId, LastYear, 3);
            dash.Budget!.FromSaved.Should().Be(80m);
        }

        (await outsider.GetAsync($"v1/account/{f.AccountId}/budget/{LastYear}/vs-actual", TestContext.Current.CancellationToken))
            .StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await outsider.GetAsync($"v1/account/{f.AccountId}/dashboard?year={LastYear}&month=3", TestContext.Current.CancellationToken))
            .StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    // ==============================|| ASSISTANT & MCP DESCRIPTIONS ||============================== //

    [Fact]
    public void AssistantAndMcp_BudgetVsActualToolDescriptions_ExplainFromSaved()
    {
        var assistantToolbox = new AccountAssistantToolbox(
            Andor.Accounts.Domain.Accounts.ValueObjects.AccountId.New(),
            Guid.NewGuid(),
            null!,
            null!,
            null!,
            null!);
        var assistantSpec = assistantToolbox.Specs.Single(s => s.Name == AccountAssistantToolbox.BudgetVsActual);
        assistantSpec.Description.Should().Contain("fromSaved").And.Contain("planned + fromSaved");

        var mcpMethod = typeof(LemvenMcpTools).GetMethod(nameof(LemvenMcpTools.BudgetVsActualAsync))!;
        var mcpDescription = mcpMethod.GetCustomAttribute<DescriptionAttribute>()!.Description;
        mcpDescription.Should().Contain("fromSaved").And.Contain("planned + fromSaved");
    }
}
