using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.RecurringMovements;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary>A planned movement that Larito marks as realized on its day.</summary>
public class MovementAutoRealizeTests
{
    [Fact]
    public async Task It_is_on_by_default_for_an_automatic_debit_and_follows_the_request_when_given()
    {
        var f = await MovementFixture.CreateAsync();

        f.Created(f.Simple()).AutoRealize.Should().BeTrue(); // the fixture's method is an automatic debit
        f.Created(f.Simple() with { AutoRealize = false }).AutoRealize.Should().BeFalse();
        f.Created(f.Simple(pm: f.Card) with { AutoRealize = null }).AutoRealize.Should().BeFalse();
    }

    [Fact]
    public async Task An_edit_without_the_flag_keeps_it_and_an_edit_with_it_changes_it()
    {
        var f = await MovementFixture.CreateAsync();
        var movement = f.Created(f.Simple() with { AutoRealize = true });
        f.Account.AddFinancialMovement(movement, f.OwnerId);

        f.Account.ReviseFinancialMovement(movement, f.Simple(120), f.OwnerId, MovementFixture.Now).IsSuccess.Should().BeTrue();
        movement.AutoRealize.Should().BeTrue();

        f.Account.ReviseFinancialMovement(movement, f.Simple(120) with { AutoRealize = false }, f.OwnerId, MovementFixture.Now);
        movement.AutoRealize.Should().BeFalse();
    }

    [Fact]
    public async Task It_is_due_only_when_planned_flagged_and_the_day_has_come()
    {
        var f = await MovementFixture.CreateAsync();
        var day = DateOnly.FromDateTime(MovementFixture.Now);
        var planned = f.Created(f.Simple() with { AutoRealize = true, Status = MovementStatus.Expected, Date = MovementFixture.Now });

        planned.IsDueForAutoRealize(day).Should().BeTrue();
        planned.IsDueForAutoRealize(day.AddDays(-1)).Should().BeFalse();

        planned.MarkRealized(null, MovementFixture.Now);
        planned.IsDueForAutoRealize(day).Should().BeFalse();

        f.Created(f.Simple() with { AutoRealize = false, Status = MovementStatus.Expected, Date = MovementFixture.Now }).IsDueForAutoRealize(day).Should().BeFalse();
    }

    [Fact]
    public async Task A_recurrence_carries_the_flag_to_its_template()
    {
        var f = await MovementFixture.CreateAsync();

        RecurringMovement.FromMovement(Guid.NewGuid(), f.Created(f.Simple() with { AutoRealize = true }), f.OwnerId, MovementFixture.Now)
            .AutoRealize.Should().BeTrue();
    }
}
