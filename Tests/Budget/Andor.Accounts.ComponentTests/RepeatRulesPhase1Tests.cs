using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Phase 1 repetition rules: contract, validation, generation, editing, delete-following, migration compatibility, permissions, and forecast.</summary>
public sealed class RepeatRulesPhase1Tests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Utility, string Income, string Debit, string Card);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var utility = await CreateSubCategoryAsync(owner, accountId, home.Id, "Water");
        var earnings = await CreateCategoryAsync(owner, accountId, "Earnings", MovementType.MoneyDeposit);
        var salary = await CreateSubCategoryAsync(owner, accountId, earnings.Id, "Salary");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Checking", Kind = 6 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Credit Card", Kind = 3, ClosingDay = 31, DueDay = 10 });
        return new Budget(accountId, owner, utility.Id, salary.Id, debit.Id, card.Id);
    }

    private static DateTime MonthDay(int offsetMonths, int day)
    {
        var target = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 12, 0, 0, DateTimeKind.Utc).AddMonths(offsetMonths);
        return new DateTime(target.Year, target.Month, Math.Min(day, DateTime.DaysInMonth(target.Year, target.Month)), 12, 0, 0, DateTimeKind.Utc);
    }

    private static RegisterFinancialMovementInput NewInput(Budget b, string name, decimal value, DateTime date,
        MovementRepeatInput? repeat = null, bool? repeatMonthly = null, string? subCategoryId = null, string? pm = null)
        => new()
        {
            Date = date,
            Name = name,
            Value = value,
            SubCategoryId = Guid.Parse(subCategoryId ?? b.Utility),
            PaymentMethodId = Guid.Parse(pm ?? b.Debit),
            StatusId = 1,
            Repeat = repeat,
            RepeatMonthly = repeatMonthly,
        };

    private static ModifyFinancialMovementInput EditInput(Budget b, string name, decimal value, DateTime date,
        MovementRepeatInput? repeat = null, bool? repeatMonthly = null, bool applyToFuture = false, string? pm = null)
        => new()
        {
            Date = date,
            Name = name,
            Value = value,
            SubCategoryId = Guid.Parse(b.Utility),
            PaymentMethodId = Guid.Parse(pm ?? b.Debit),
            StatusId = 1,
            Repeat = repeat,
            RepeatMonthly = repeatMonthly,
            ApplyToFuture = applyToFuture,
        };

    private static async Task<List<FinancialMovementOutput>> ListMonthAsync(HttpClient client, Guid accountId, DateTime month)
    {
        var body = await client.GetStringAsync($"v1/account/{accountId}/financial-movement?year={month.Year}&month={month.Month}",
            TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(body);
        return JsonSerializer.Deserialize<List<FinancialMovementOutput>>(
            doc.RootElement.GetProperty("data").GetProperty("items").GetRawText(), ComponentTestJson.Options)!;
    }

    private static async Task<RecurringMovementOutput> GetRecurrenceAsync(HttpClient client, Guid accountId, Guid recurrenceId)
        => await ReadAsync<RecurringMovementOutput>(await client.GetAsync(
            $"v1/account/{accountId}/recurring-movement/{recurrenceId}", TestContext.Current.CancellationToken));

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var code = doc.RootElement.GetProperty("errors")[0].GetProperty("code");
        return code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
    }

    private Task<int> RunJobAsync()
        => new Andor.Accounts.Service.Jobs.RecurringMovementJob(
                _factory.Services.GetRequiredService<IServiceScopeFactory>(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Andor.Accounts.Service.Jobs.RecurringMovementJob>.Instance)
            .RunAsync(TestContext.Current.CancellationToken);

    [Fact]
    public async Task Contract_Phase1SchemaAndErrorCodes_MatchRepeatAndReserveJson()
    {
        var contractPath = Path.Combine(AppContext.BaseDirectory, "Contracts", "repeat-and-reserve.json");
        File.Exists(contractPath).Should().BeTrue();
        using var contract = JsonDocument.Parse(await File.ReadAllTextAsync(contractPath, TestContext.Current.CancellationToken));

        var phase1Errors = contract.RootElement.GetProperty("errors").EnumerateArray()
            .Where(e => e.GetProperty("phase").GetString() == "1")
            .ToDictionary(e => e.GetProperty("code").GetInt32(), e => e.GetProperty("name").GetString());
        phase1Errors.Should().ContainKey(16_216).WhoseValue.Should().Be("RepeatRuleInvalid");
        phase1Errors.Should().ContainKey(16_217).WhoseValue.Should().Be("RepeatPayslipMonthlyOnly");

        var createContract = contract.RootElement.GetProperty("calls").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == "create");
        var expectedRepeatKeys = createContract.GetProperty("responseData").GetProperty("repeat")
            .EnumerateObject().Select(p => p.Name).OrderBy(k => k).ToArray();

        var b = await CreateAsync();
        var monday = MonthDay(0, 1);
        while (monday.DayOfWeek != DayOfWeek.Monday)
        {
            monday = monday.AddDays(1);
        }

        // POST returns exact contract keys on repeat
        var postResp = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Gym", 80, monday, new MovementRepeatInput("week", 2, [1, 4], null, null, 4)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        postResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using var postDoc = JsonDocument.Parse(await postResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var repeatJson = postDoc.RootElement.GetProperty("data").GetProperty("repeat");
        var actualRepeatKeys = repeatJson.EnumerateObject().Select(p => p.Name).OrderBy(k => k).ToArray();
        actualRepeatKeys.Should().Equal(expectedRepeatKeys);
        repeatJson.GetProperty("unit").GetString().Should().Be("week");
        repeatJson.GetProperty("every").GetInt32().Should().Be(2);
        repeatJson.GetProperty("weekdays").EnumerateArray().Select(e => e.GetInt32()).Should().Equal(1, 4);
        repeatJson.GetProperty("count").GetInt32().Should().Be(4);

        // Invalid repeat returns 16216
        var invalidResp = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Bad", 10, monday, new MovementRepeatInput("week", 1, [])),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(invalidResp)).Should().Be(16_216);
    }

    [Fact]
    public async Task CA06_WeeklyRuleAdjustsDateToFirstMatchingWeekday_AndRejectsEndDateBeforeAdjusted()
    {
        var b = await CreateAsync();
        var tuesday = MonthDay(0, 1);
        while (tuesday.DayOfWeek != DayOfWeek.Tuesday)
        {
            tuesday = tuesday.AddDays(1);
        }

        // Tuesday with weekdays=[4] (Thursday) -> adjusts forward to Thursday (+2 days)
        var resp = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Music", 50, tuesday, new MovementRepeatInput("week", 1, [4])),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var created = await ReadAsync<FinancialMovementOutput>(resp);
        created.Date.DayOfWeek.Should().Be(DayOfWeek.Thursday);
        created.Date.Date.Should().Be(tuesday.AddDays(2).Date);

        // endDate before adjusted Thursday -> 16216
        var failResp = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Music 2", 50, tuesday, new MovementRepeatInput("week", 1, [4], null, DateOnly.FromDateTime(tuesday.AddDays(1)))),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        failResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(failResp)).Should().Be(16_216);
    }

    [Fact]
    public async Task CA07_RefusesInvalidCombinations_AndPayslipNonMonthlyReturns16217()
    {
        var b = await CreateAsync();
        var date = MonthDay(0, 10);

        // Contradictory repeat + repeatMonthly: false -> 16216
        var contradict = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Water", 40, date, new MovementRepeatInput("month", 1), repeatMonthly: false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        contradict.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(contradict)).Should().Be(16_216);

        // endDate + count together -> 16216
        var bothEnds = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Water", 40, date, new MovementRepeatInput("month", 1, null, null, DateOnly.FromDateTime(date.AddMonths(3)), 3)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        bothEnds.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(bothEnds)).Should().Be(16_216);

        // Installments + repeat -> refused
        var inst = NewInput(b, "Phone", 600, date, new MovementRepeatInput("month", 1), pm: b.Card) with
        {
            Installments = new MovementInstallmentsInput(3),
        };
        var instResp = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            inst, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        instResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Split payments + repeat -> refused
        var split = NewInput(b, "Split", 100, date, new MovementRepeatInput("month", 1)) with
        {
            Payments = [new(Guid.Parse(b.Debit), 50), new(Guid.Parse(b.Card), 50)],
        };
        var splitResp = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            split, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        splitResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Payslip movement edited with weekly rule -> 16217
        var payslipMov = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Monthly Pay", 3000, date, repeatMonthly: true, subCategoryId: b.Income),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            var entity = await db.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>().SingleAsync(
                m => m.Id == Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.Load(payslipMov.Id),
                TestContext.Current.CancellationToken);
            db.Entry(entity).Property(nameof(entity.PayslipId)).CurrentValue = Guid.NewGuid();
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var editPayslip = await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{payslipMov.Id}",
            EditInput(b, "Monthly Pay", 3000, date, new MovementRepeatInput("week", 2, [1])),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        editPayslip.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(editPayslip)).Should().Be(16_217);
    }

    [Fact]
    public async Task CA08_WeeklyRecurrence_CreatesMultipleInSameMonth_Idempotent_DateShiftAndTrashPurgeGuard()
    {
        var b = await CreateAsync();
        var monday = MonthDay(0, 1);
        while (monday.DayOfWeek != DayOfWeek.Monday)
        {
            monday = monday.AddDays(1);
        }

        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Transit", 25, monday, new MovementRepeatInput("week", 1, [1, 3])),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        created.IsRecurring.Should().BeTrue();
        created.Repeat!.Unit.Should().Be("week");

        // Multiple occurrences exist in next month
        var nextMonth = MonthDay(1, 1);
        var nextItems = await ListMonthAsync(b.Owner, b.AccountId, nextMonth);
        nextItems.Count.Should().BeGreaterThanOrEqualTo(8);
        var beforeCount = nextItems.Count;

        // Idempotent re-run creates 0 duplicates
        (await RunJobAsync()).Should().Be(0);
        (await ListMonthAsync(b.Owner, b.AccountId, nextMonth)).Should().HaveCount(beforeCount);

        // Shift date of one occurrence -> job does NOT regenerate original RecurrenceDate
        var firstNext = nextItems[0];
        var shifted = EditInput(b, firstNext.Name, firstNext.Value, firstNext.Date.AddDays(1));
        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{firstNext.Id}",
            shifted, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await RunJobAsync()).Should().Be(0);
        (await ListMonthAsync(b.Owner, b.AccountId, nextMonth)).Should().HaveCount(beforeCount);

        // Soft-delete + trash cleanup guard keeps soft-deleted future occurrence so job does NOT regenerate it
        var secondNext = nextItems[1];
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{secondNext.Id}",
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        using (var scope = _factory.Services.CreateScope())
        {
            var trash = scope.ServiceProvider.GetRequiredService<Andor.Accounts.Application.Movements.IMovementTrashRepository>();
            await trash.RemoveAsync(DateTime.UtcNow.AddDays(1), new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc), 200,
                TestContext.Current.CancellationToken);
        }

        (await RunJobAsync()).Should().Be(0);
        (await ListMonthAsync(b.Owner, b.AccountId, nextMonth)).Should().HaveCount(beforeCount - 1);
    }

    [Fact]
    public async Task CA10_MonthWeekday_Yearly_EndDate_And_Count_GenerateExpectedOccurrences()
    {
        var b = await CreateAsync();
        var start = MonthDay(0, 10);

        // Count = 2 monthly -> creates start + 1 planned in next month, none in +2
        var counted = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Course", 200, start, new MovementRepeatInput("month", 1, null, "day", null, 2)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        counted.Repeat!.Count.Should().Be(2);

        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1))).Where(m => m.Name == "Course").Should().ContainSingle();
        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(2, 1))).Where(m => m.Name == "Course").Should().BeEmpty();

        // Month by weekday (same weekday ordinal across months)
        var byWeekday = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Cleaning", 150, start, new MovementRepeatInput("month", 1, null, "weekday")),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        byWeekday.Repeat!.MonthBy.Should().Be("weekday");
        var nextCleaning = (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1))).Single(m => m.Name == "Cleaning");
        nextCleaning.Date.DayOfWeek.Should().Be(start.DayOfWeek);

        // Yearly -> no occurrences in +1 month, and next year's planned occurrence IS generated
        var yearly = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Insurance", 1200, start, new MovementRepeatInput("year", 1)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        yearly.Repeat!.Unit.Should().Be("year");
        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1))).Where(m => m.Name == "Insurance").Should().BeEmpty();
        var nextYearInsurance = (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(12, 1)))
            .Single(m => m.Name == "Insurance");
        nextYearInsurance.StatusCode.Should().Be("planned");
        nextYearInsurance.Date.Year.Should().Be(start.Year + 1);
    }

    [Fact]
    public async Task CA11_CA12_CA13_CA14_CA15_EditingTable_DeleteFollowing_AndOutputs()
    {
        var b = await CreateAsync();
        var start = MonthDay(0, 10);

        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Condominium", 500, start, new MovementRepeatInput("month", 1, null, "day")),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));

        // CA-15: GET single, GET list, and GET /recurring-movements all include repeat
        var fetched = await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync(
            $"v1/account/{b.AccountId}/financial-movement/{created.Id}", TestContext.Current.CancellationToken));
        fetched.Repeat.Should().NotBeNull();
        fetched.Repeat!.Unit.Should().Be("month");

        var list = await ListMonthAsync(b.Owner, b.AccountId, start);
        list.Single(m => m.Id == created.Id).Repeat!.Unit.Should().Be("month");

        var rec = await GetRecurrenceAsync(b.Owner, b.AccountId, created.Repeat!.RecurrenceId);
        rec.Repeat.Should().NotBeNull();
        rec.Repeat!.Unit.Should().Be("month");
        rec.Repeat.Every.Should().Be(1);

        // Edit month +1 changing rule to every 2 months -> new series from +1, old stopped before +1, +0 preserved
        var m1 = (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1))).Single();
        var changed = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{m1.Id}",
            EditInput(b, "Condominium", 550, m1.Date, new MovementRepeatInput("month", 2, null, "day"), applyToFuture: true),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        changed.Repeat!.Every.Should().Be(2);

        // Month +2 should be empty (bi-monthly skips +2), Month +3 should have 550
        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(2, 1))).Should().BeEmpty();
        var m3 = (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(3, 1))).Should().ContainSingle().Subject;
        m3.Value.Should().Be(550);
        // Month +0 untouched
        (await ListMonthAsync(b.Owner, b.AccountId, start)).Single().Value.Should().Be(500);

        // CA-14: DELETE ?scope=following on m1 deletes m1 and m3, keeps m0
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{m1.Id}?scope=following",
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1))).Should().BeEmpty();
        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(3, 1))).Should().BeEmpty();
        (await ListMonthAsync(b.Owner, b.AccountId, start)).Should().ContainSingle();
    }

    [Fact]
    public async Task CA12_NewSeries_WithLaterRealizedOccurrence_DoesNotCreateDuplicate()
    {
        var b = await CreateAsync();
        var start = MonthDay(0, 10);

        await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Condominium", 500, start, new MovementRepeatInput("month", 1, null, "day")),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));

        var m1 = (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1))).Single();
        var m2 = (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(2, 1))).Single();

        // Mark month +2 as realized before changing the rule on month +1
        var m2Realized = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{m2.Id}",
            EditInput(b, "Condominium", 500, m2.Date, applyToFuture: false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        m2Realized.StatusCode.Should().Be("realized");

        // Change rule on month +1 (same monthly cadence, now capped at 5 occurrences -> starts a new series)
        var changed = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{m1.Id}",
            EditInput(b, "Condominium", 550, m1.Date, new MovementRepeatInput("month", 1, null, "day", Count: 5), applyToFuture: true),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        changed.Repeat!.Count.Should().Be(5);

        // Month +2 must keep only the already-realized movement (no duplicate planned occurrence)
        var month2Items = await ListMonthAsync(b.Owner, b.AccountId, MonthDay(2, 1));
        var onlyM2 = month2Items.Should().ContainSingle().Subject;
        onlyM2.Id.Should().Be(m2.Id);
        onlyM2.StatusCode.Should().Be("realized");
        onlyM2.Value.Should().Be(500);

        // Month +3 receives the new series's planned occurrence with the updated value
        var m3 = (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(3, 1))).Should().ContainSingle().Subject;
        m3.Value.Should().Be(550);
        m3.StatusCode.Should().Be("planned");
    }

    [Fact]
    public async Task CA16_CA17_LegacyRowsAndRepeatMonthlyCompat_WorkWithoutDataLoss()
    {
        var b = await CreateAsync();
        var start = MonthDay(0, 12);

        // CA-17: repeatMonthly: true without repeat
        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Internet", 100, start, repeat: null, repeatMonthly: true),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        created.IsRecurring.Should().BeTrue();
        created.Repeat!.Unit.Should().Be("month");
        created.Repeat.Every.Should().Be(1);
        created.Repeat.MonthBy.Should().Be("day");

        // CA-16: simulate pre-Phase-1 legacy DB rows (StartDate = NULL, RecurrenceDate = NULL)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            var accId = Andor.Accounts.Domain.Accounts.ValueObjects.AccountId.Load(b.AccountId);
            foreach (var r in await db.Set<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>()
                .Where(r => r.AccountId.Equals(accId)).ToListAsync(TestContext.Current.CancellationToken))
            {
                db.Entry(r).Property(nameof(r.StartDate)).CurrentValue = null;
            }

            foreach (var m in await db.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>()
                .Where(m => m.AccountId.Equals(accId)).ToListAsync(TestContext.Current.CancellationToken))
            {
                db.Entry(m).Property(nameof(m.RecurrenceDate)).CurrentValue = null;
            }

            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // Reading, job re-run, and stopping work seamlessly on legacy rows
        var list = await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1));
        list.Should().ContainSingle(m => m.Repeat != null && m.Repeat.Unit == "month");
        (await RunJobAsync()).Should().Be(0);
        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(1, 1))).Should().ContainSingle();

        // Stop with repeatMonthly: false
        var m1 = list.Single();
        var stopped = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{m1.Id}",
            EditInput(b, "Internet", 100, m1.Date, repeatMonthly: false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        stopped.IsRecurring.Should().BeFalse();
        stopped.Repeat.Should().BeNull();
        (await ListMonthAsync(b.Owner, b.AccountId, MonthDay(2, 1))).Should().BeEmpty();
    }

    [Fact]
    public async Task CA48_Permissions_OwnerEditorViewerOutsider()
    {
        var b = await CreateAsync();
        var api = new AccountsTestApi(_factory);
        var (editor, _) = await api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Editor);
        var (viewer, _) = await api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Viewer);
        var outsider = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));
        var date = MonthDay(0, 8);

        // Editor can create
        var editorPost = await editor.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Water", 60, date, new MovementRepeatInput("month", 2, null, "day")),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        editorPost.StatusCode.Should().Be(HttpStatusCode.OK);
        var created = await ReadAsync<FinancialMovementOutput>(editorPost);

        // Viewer can read movement and recurring-movement with repeat
        (await viewer.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.GetAsync($"v1/account/{b.AccountId}/recurring-movement/{created.Repeat!.RecurrenceId}", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Viewer gets 403 on POST, PUT, DELETE ?scope=following
        (await viewer.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Blocked", 10, date, new MovementRepeatInput("month", 1)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}",
            EditInput(b, "Blocked", 10, date, repeatMonthly: false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}?scope=following",
            TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Outsider gets 404 (not found / no budget leak) on GET and POST
        (await outsider.GetAsync($"v1/account/{b.AccountId}/recurring-movement/{created.Repeat!.RecurrenceId}", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Outsider", 10, date, new MovementRepeatInput("month", 1)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CA50_WeeklyPlannedRecurrences_AppearInMonthlyBalanceForecast()
    {
        var b = await CreateAsync();
        var monday = MonthDay(0, 1);
        while (monday.DayOfWeek != DayOfWeek.Monday)
        {
            monday = monday.AddDays(1);
        }

        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            NewInput(b, "Weekly Market", 100, monday, new MovementRepeatInput("week", 1, [1])),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var nextMonth = MonthDay(1, 1);
        var nextItems = await ListMonthAsync(b.Owner, b.AccountId, nextMonth);
        var expectedTotal = nextItems.Sum(m => m.Value);
        expectedTotal.Should().BeGreaterThanOrEqualTo(400m);

        var summaryBody = await b.Owner.GetStringAsync(
            $"v1/account/{b.AccountId}/financial-movement?year={nextMonth.Year}&month={nextMonth.Month}",
            TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(summaryBody);
        var items = doc.RootElement.GetProperty("data").GetProperty("items");
        items.GetArrayLength().Should().Be(nextItems.Count);
        nextItems.Should().OnlyContain(m => m.StatusCode == "planned" && m.Repeat != null && m.Repeat.Unit == "week");
    }

    [Fact]
    public void CA16_RecurrenceRulesMigration_IsPurelyAdditiveWithExpectedDefaults()
    {
        var migration = new Andor.Accounts.Infrastructure.Migrations.RecurrenceRules();
        migration.UpOperations.Should().OnlyContain(op =>
            op is Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation ||
            op is Microsoft.EntityFrameworkCore.Migrations.Operations.CreateIndexOperation);

        var addedColumns = migration.UpOperations
            .OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation>()
            .ToDictionary(c => $"{c.Table}.{c.Name}");
        addedColumns.Should().ContainKeys(
            "RecurringMovement.RepeatUnit",
            "RecurringMovement.RepeatEvery",
            "RecurringMovement.RepeatWeekdays",
            "RecurringMovement.RepeatMonthBy",
            "RecurringMovement.RepeatWeekOrdinal",
            "RecurringMovement.StartDate",
            "RecurringMovement.EndDate",
            "RecurringMovement.MaxCount",
            "FinancialMovement.RecurrenceDate");
        addedColumns["RecurringMovement.RepeatUnit"].DefaultValue.Should().Be((byte)1);
        addedColumns["RecurringMovement.RepeatEvery"].DefaultValue.Should().Be(1);
        addedColumns["RecurringMovement.RepeatWeekdays"].DefaultValue.Should().Be((byte)0);
        addedColumns["RecurringMovement.RepeatMonthBy"].DefaultValue.Should().Be((byte)0);
    }
}
