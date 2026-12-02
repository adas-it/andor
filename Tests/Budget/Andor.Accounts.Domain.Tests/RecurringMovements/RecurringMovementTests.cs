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
    public async Task MonthsDue_TheNext3_NeverTheStartNorThePast()
    {
        var recurrence = await FromAsync(new DateTime(2026, 9, 8, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal([new(2026, 10, 1), new(2026, 11, 1), new(2026, 12, 1)], recurrence.MonthsDue(new DateOnly(2026, 9, 20)));
        Assert.Equal([new(2027, 1, 1), new(2027, 2, 1), new(2027, 3, 1), new(2027, 4, 1)], recurrence.MonthsDue(new DateOnly(2027, 1, 5)));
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
}
