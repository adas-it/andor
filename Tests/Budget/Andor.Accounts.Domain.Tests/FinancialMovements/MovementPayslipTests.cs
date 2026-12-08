using Andor.Accounts.Domain.RecurringMovements;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary>What links the movements of one payslip, also in the months it repeats.</summary>
public class MovementPayslipTests
{
    [Fact]
    public async Task The_payslip_is_taken_on_creation_and_an_edit_keeps_it()
    {
        var f = await MovementFixture.CreateAsync();
        var payslip = Guid.NewGuid();
        var movement = f.Created(f.Simple() with { PayslipId = payslip });

        f.Account.AddFinancialMovement(movement, f.OwnerId);

        var revised = f.Account.ReviseFinancialMovement(movement, f.Simple(120) with { PayslipId = Guid.NewGuid() }, f.OwnerId,
            MovementFixture.Now);

        revised.IsSuccess.Should().BeTrue();
        movement.PayslipId.Should().Be(payslip);
    }

    [Fact]
    public async Task The_recurrences_of_one_payslip_link_the_movements_of_each_month()
    {
        var f = await MovementFixture.CreateAsync();
        var payslip = Guid.NewGuid();
        var first = RecurringMovement.FromMovement(Guid.NewGuid(), f.Created(f.Simple() with { PayslipId = payslip }), f.OwnerId,
            MovementFixture.Now);
        var second = RecurringMovement.FromMovement(Guid.NewGuid(), f.Created(f.Simple(30) with { PayslipId = payslip }), f.OwnerId,
            MovementFixture.Now);
        var october = new DateOnly(2026, 10, 1);

        var linked = first.PayslipIn(october)!.Value;
        second.PayslipIn(october).Should().Be(linked);
        first.PayslipIn(october.AddMonths(1)).Should().NotBe(linked);
        linked.Should().NotBe(payslip);
    }

    [Fact]
    public async Task A_movement_without_a_payslip_repeats_without_one()
    {
        var f = await MovementFixture.CreateAsync();
        var recurrence = RecurringMovement.FromMovement(Guid.NewGuid(), f.Created(f.Simple()), f.OwnerId, MovementFixture.Now);

        recurrence.PayslipIn(new DateOnly(2026, 10, 1)).Should().BeNull();
    }
}
