using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Accounts.Domain.Tests.FinancialMovements;

namespace Andor.Accounts.Domain.Tests.RecurringMovements;

public class RecurringMovementTests
{
    private static async Task<RecurringMovement> FromAsync(DateTime date)
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple(date: date));
        return RecurringMovement.FromMovement(Guid.NewGuid(), movement!, f.OwnerId, MovementFixture.Now);
    }

    [Fact]
    public async Task Template_CopiesTheMovement()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Split((f.Tv, 25), (f.Internet, 70)));

        var recurrence = RecurringMovement.FromMovement(Guid.NewGuid(), movement!, f.OwnerId, MovementFixture.Now);

        Assert.Equal("MEO", recurrence.Name);
        Assert.Equal(95, recurrence.Value);
        Assert.Null(recurrence.SubCategoryId);
        Assert.Equal([25m, 70m], recurrence.Lines.Select(l => l.Value).ToArray());
        Assert.Equal(20, recurrence.DayOfMonth);
        Assert.Equal(new DateOnly(2026, 9, 1), recurrence.StartMonth);
    }

    [Fact]
    public async Task MonthsDue_ThroughEndOfYear_AndAtLeastMonthsAhead_NeverTheStartNorThePast()
    {
        var recurrence = await FromAsync(new DateTime(2026, 9, 8, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal([new(2026, 10, 1), new(2026, 11, 1), new(2026, 12, 1)], recurrence.MonthsDue(new DateOnly(2026, 9, 20)));
        Assert.Equal(
            Enumerable.Range(1, 12).Select(m => new DateOnly(2027, m, 1)).ToArray(),
            recurrence.MonthsDue(new DateOnly(2027, 1, 5)));
        Assert.Equal(
            [new(2026, 11, 1), new(2026, 12, 1), new(2027, 1, 1), new(2027, 2, 1)],
            recurrence.MonthsDue(new DateOnly(2026, 11, 10)));
    }

    [Fact]
    public async Task DatesDue_MonthlyGeneratesUntilYearEnd_AndRulesGenerateThroughNextYear()
    {
        var f = await MovementFixture.CreateAsync();

        // Monthly starting Jan 10 -> creates Feb..Dec of the same year
        var (_, monthlyMov) = f.Create(f.Simple(date: new DateTime(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc)));
        var monthly = RecurringMovement.FromMovement(Guid.NewGuid(), monthlyMov!, f.OwnerId, MovementFixture.Now);
        Assert.Equal(
            Enumerable.Range(2, 11).Select(m => new DateOnly(2027, m, 10)).ToArray(),
            monthly.DatesDue(new DateOnly(2027, 1, 10)));

        // Yearly starting Jan 10 -> creates next year's occurrence
        Assert.True(RecurrenceRule.TryCreate("year", 1, null, null, null, null, out var yearlyRule));
        var yearly = RecurringMovement.FromMovement(Guid.NewGuid(), monthlyMov!, f.OwnerId, MovementFixture.Now, yearlyRule);
        Assert.Equal([new DateOnly(2028, 1, 10)], yearly.DatesDue(new DateOnly(2027, 1, 10)));

        // Semi-annual starting Jan 10 -> creates Jul 2027, Jan 2028, Jul 2028
        Assert.True(RecurrenceRule.TryCreate("month", 6, null, "day", null, null, out var semiAnnualRule));
        var semiAnnual = RecurringMovement.FromMovement(Guid.NewGuid(), monthlyMov!, f.OwnerId, MovementFixture.Now, semiAnnualRule);
        Assert.Equal(
            [new DateOnly(2027, 7, 10), new DateOnly(2028, 1, 10), new DateOnly(2028, 7, 10)],
            semiAnnual.DatesDue(new DateOnly(2027, 1, 10)));

        // Every 2 years -> creates occurrence 2 years ahead
        Assert.True(RecurrenceRule.TryCreate("year", 2, null, null, null, null, out var biennialRule));
        var biennial = RecurringMovement.FromMovement(Guid.NewGuid(), monthlyMov!, f.OwnerId, MovementFixture.Now, biennialRule);
        Assert.Equal([new DateOnly(2029, 1, 10)], biennial.DatesDue(new DateOnly(2027, 1, 10)));
    }

    [Fact]
    public async Task Day31_UsesTheLastDayOfShortMonths()
    {
        var recurrence = await FromAsync(new DateTime(2026, 8, 31, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc), recurrence.DateIn(new DateOnly(2026, 9, 1)));
        Assert.Equal(28, recurrence.DateIn(new DateOnly(2027, 2, 1)).Day);
        Assert.Equal(31, recurrence.DateIn(new DateOnly(2026, 10, 1)).Day);
    }

    [Fact]
    public async Task Stopped_DueNothing()
    {
        var recurrence = await FromAsync(new DateTime(2026, 9, 8, 12, 0, 0, DateTimeKind.Utc));

        recurrence.Stop(new DateTime(2026, 9, 8), Guid.NewGuid(), MovementFixture.Now);

        Assert.False(recurrence.IsActive);
        Assert.Equal(new DateOnly(2026, 9, 1), recurrence.EndMonth);
        Assert.Empty(recurrence.MonthsDue(new DateOnly(2026, 9, 20)));
    }

    [Fact]
    public async Task UpdateFrom_FollowsTheEditedMovement()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        var recurrence = RecurringMovement.FromMovement(Guid.NewGuid(), movement!, f.OwnerId, MovementFixture.Now);
        _ = movement!.Update(f.Simple(120, date: new DateTime(2026, 9, 12, 12, 0, 0, DateTimeKind.Utc)), f.OwnerId, MovementFixture.Now);

        recurrence.UpdateFrom(movement, f.OwnerId, MovementFixture.Now);

        Assert.Equal(120, recurrence.Value);
        Assert.Equal(12, recurrence.DayOfMonth);
        Assert.Equal(f.OwnerId, recurrence.UpdatedByUserId);
        _ = FinancialMovementId.New();
    }

    [Fact]
    public async Task FromMovement_WithWeeklyRule_PersistsFlatScalarColumnsAndProducesDueDates()
    {
        var f = await MovementFixture.CreateAsync();
        var start = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc); // Monday
        var (_, movement) = f.Create(f.Simple(date: start));
        var weekdays = RecurrenceRule.ToMask([1, 5]);
        Assert.True(RecurrenceRule.TryCreate("week", 2, [1, 5], null, new DateOnly(2026, 6, 30), null, out var rule));

        var rec = RecurringMovement.FromMovement(Guid.NewGuid(), movement!, f.OwnerId, MovementFixture.Now, rule);

        Assert.Equal(RecurrenceUnit.Week, rec.RepeatUnit);
        Assert.Equal(2, rec.RepeatEvery);
        Assert.Equal(weekdays, rec.RepeatWeekdays);
        Assert.Equal(new DateOnly(2026, 6, 1), rec.StartDate);
        Assert.Equal(new DateOnly(2026, 6, 30), rec.EndDate);
        Assert.Equal(
            [
                new DateOnly(2026, 6, 5),
                new DateOnly(2026, 6, 15),
                new DateOnly(2026, 6, 19),
                new DateOnly(2026, 6, 29),
            ],
            rec.DatesDue(new DateOnly(2026, 6, 30)));
    }

    [Fact]
    public async Task StopBefore_CapsEndDateAndStopsGeneratingAfterCutoff()
    {
        var recurrence = await FromAsync(new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc));

        recurrence.StopBefore(new DateOnly(2026, 3, 15), Guid.NewGuid(), MovementFixture.Now);

        Assert.False(recurrence.IsActive);
        Assert.Equal(new DateOnly(2026, 3, 14), recurrence.EndDate);
        Assert.Empty(recurrence.DatesDue(new DateOnly(2026, 6, 30)));
        Assert.Equal(
            [new DateOnly(2026, 1, 15), new DateOnly(2026, 2, 15)],
            recurrence.Rule.DatesUntil(recurrence.EffectiveStartDate, new DateOnly(2026, 6, 30)));
    }

    [Fact]
    public async Task EffectiveRecurrenceDate_PreservesOriginalOccurrenceOnDateShift_AndRollsBackOnFailedUpdate()
    {
        var f = await MovementFixture.CreateAsync();
        var originalDate = new DateTime(2026, 4, 10, 12, 0, 0, DateTimeKind.Utc);
        var recId = Guid.NewGuid();
        var (_, movement) = f.Create(f.Simple(date: originalDate) with { RecurrenceId = recId });
        Assert.Equal(new DateOnly(2026, 4, 10), movement!.EffectiveRecurrenceDate);

        var shifted = new DateTime(2026, 4, 12, 12, 0, 0, DateTimeKind.Utc);
        var ok = movement.Update(f.Simple(date: shifted) with { RecurrenceId = recId }, f.OwnerId, MovementFixture.Now);
        Assert.True(ok.IsSuccess);

        Assert.Equal(new DateOnly(2026, 4, 10), movement.RecurrenceDate);
        Assert.Equal(new DateOnly(2026, 4, 10), movement.EffectiveRecurrenceDate);

        // Failed update (negative value) rolls back RecurrenceDate via Snapshot/Restore
        var failed = movement.Update(
            f.Simple(-10, date: new DateTime(2026, 4, 20, 12, 0, 0, DateTimeKind.Utc)) with
            {
                RecurrenceId = recId,
                RecurrenceDate = new DateOnly(2026, 4, 20),
            }, f.OwnerId, MovementFixture.Now);
        Assert.True(failed.IsFailure);
        Assert.Equal(new DateOnly(2026, 4, 10), movement.RecurrenceDate);

        var state = Andor.Accounts.Domain.FinancialMovements.MovementState.Of(movement);
        Assert.Equal(recId, state.RecurrenceId);
        Assert.Equal(new DateOnly(2026, 4, 10), state.RecurrenceDate);
    }

    [Fact]
    public async Task Template_CopiesAndShiftsCashbackDiscount_AndClearsWhenRemoved()
    {
        var f = await MovementFixture.CreateAsync();
        var start = new DateTime(2027, 1, 12, 12, 0, 0, DateTimeKind.Utc);
        var cashback = new MovementDiscount(84.62m, DiscountKind.Cashback, new DateOnly(2027, 1, 15), OnInvoice: true);
        var movement = f.Created(f.Simple(524m, f.Card, date: start) with { Discount = cashback });

        var recurrence = RecurringMovement.FromMovement(Guid.NewGuid(), movement, f.OwnerId, MovementFixture.Now);

        Assert.Equal(84.62m, recurrence.DiscountValue);
        Assert.Equal(DiscountKind.Cashback, recurrence.DiscountKind);
        Assert.Equal(3, recurrence.DiscountOffsetDays);
        Assert.True(recurrence.CashbackOnInvoice);
        var febDiscount = recurrence.DiscountFor(new DateOnly(2027, 2, 12));
        Assert.Equal(new MovementDiscount(84.62m, DiscountKind.Cashback, new DateOnly(2027, 2, 15), OnInvoice: true), febDiscount);

        _ = movement.Update(f.Simple(524m, f.Card, date: start) with { Discount = null }, f.OwnerId, MovementFixture.Now);
        recurrence.UpdateFrom(movement, f.OwnerId, MovementFixture.Now);

        Assert.Null(recurrence.DiscountValue);
        Assert.Null(recurrence.DiscountKind);
        Assert.Null(recurrence.DiscountOffsetDays);
        Assert.False(recurrence.CashbackOnInvoice);
        Assert.Null(recurrence.DiscountFor(new DateOnly(2027, 2, 12)));
    }

    [Fact]
    public async Task CashbackCredit_CannotBeMarkedRecurring()
    {
        var f = await MovementFixture.CreateAsync();
        var start = MovementFixture.Now;
        var purchase = f.Created(f.Simple(524m, date: start) with
        {
            Discount = new MovementDiscount(84.62m, DiscountKind.Cashback, DateOnly.FromDateTime(start)),
        });
        var credit = f.Account.SyncCashbackCredit(purchase, null, f.OwnerId, start).Credit!;

        var result = credit.Update(f.Simple(84.62m, date: start) with { RecurrenceId = Guid.NewGuid() }, f.OwnerId, start);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == FinancialMovementErrorCode.RepeatRuleInvalid);
    }
}
