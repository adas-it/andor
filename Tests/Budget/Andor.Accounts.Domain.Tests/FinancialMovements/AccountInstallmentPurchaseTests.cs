using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class AccountInstallmentPurchaseTests
{
    private static readonly DateTime Now = MovementFixture.Now;

    private static (DomainResult Result, IReadOnlyList<FinancialMovement> Movements) Build(MovementFixture f, MovementDetails details,
        InstallmentPurchase plan)
        => f.Account.BuildInstallmentPurchase(FinancialMovementId.New(), details, plan, f.OwnerId, Now);

    [Theory]
    [InlineData(899, 10, 89.90, 89.90)]
    [InlineData(100, 3, 33.34, 33.33)]
    [InlineData(0.05, 2, 0.03, 0.02)]
    public void What_does_not_divide_goes_to_the_first(double total, int count, double first, double others)
    {
        var parts = InstallmentPurchase.Split((decimal)total, count);

        Assert.Equal(count, parts.Count);
        Assert.Equal((decimal)first, parts[0]);
        Assert.All(parts.Skip(1), p => Assert.Equal((decimal)others, p));
        Assert.Equal((decimal)total, parts.Sum());
    }

    [Fact]
    public async Task Creates_one_movement_per_month_each_in_the_following_invoice()
    {
        var f = await MovementFixture.CreateAsync();
        // bought on the 20th, after the closing day (18): the first invoice is October, the last crosses the year
        var (result, movements) = Build(f, f.Simple(899m, f.Card), new InstallmentPurchase(10));

        Assert.True(result.IsSuccess);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => Now.AddMonths(i)), movements.Select(m => m.Date));
        Assert.Equal((2026, 10), (movements[0].InvoiceYear, movements[0].InvoiceMonth));
        Assert.Equal((2027, 1), (movements[3].InvoiceYear, movements[3].InvoiceMonth));
        Assert.Equal((2027, 7), (movements[9].InvoiceYear, movements[9].InvoiceMonth));
        Assert.Equal(Enumerable.Range(1, 10), movements.Select(m => m.Installment!.Number));
        Assert.All(movements, m => Assert.Equal(10, m.Installment!.Total));
        Assert.Single(movements.Select(m => m.Installment!.GroupId).Distinct());
        Assert.All(movements, m => Assert.Equal(89.90m, m.Value));
        Assert.Equal(MovementStatus.Accomplished, movements[0].Status);
        Assert.All(movements.Skip(1), m => Assert.Equal(MovementStatus.Expected, m.Status));
    }

    [Fact]
    public async Task A_day_the_month_does_not_have_becomes_its_last_day()
    {
        var f = await MovementFixture.CreateAsync();
        var january = new DateTime(2026, 1, 31, 12, 0, 0, DateTimeKind.Utc);

        var (_, movements) = Build(f, f.Simple(90m, f.Card, january), new InstallmentPurchase(3));

        Assert.Equal([31, 28, 31], movements.Select(m => m.Date.Day));
        Assert.Equal([2, 3, 4], movements.Select(m => m.InvoiceMonth!.Value));
    }

    private static InstallmentPlanRow Row(int number, int month, int day, decimal value)
        => new(number, new DateTime(2026, month, day, 12, 0, 0, DateTimeKind.Utc), value);

    [Fact]
    public async Task A_bank_plan_keeps_its_values_and_dates_and_two_may_share_an_invoice()
    {
        var f = await MovementFixture.CreateAsync();
        // the card closes on the 18th: the 2nd and the 9th of March are both in the March invoice
        InstallmentPlanRow[] plan = [Row(1, 3, 2, 44.33m), Row(2, 3, 9, 44.26m), Row(3, 4, 9, 44.19m)];

        var (result, movements) = Build(f, f.Simple(100m, f.Card), new InstallmentPurchase(3, plan));

        Assert.True(result.IsSuccess);
        Assert.Equal([44.33m, 44.26m, 44.19m], movements.Select(m => m.Value));
        Assert.Equal(plan.Select(r => r.Date), movements.Select(m => m.Date));
        Assert.Equal([3, 3, 4], movements.Select(m => m.InvoiceMonth!.Value));
        Assert.Equal([1, 2, 3], movements.Select(m => m.Installment!.Number));
    }

    [Fact]
    public async Task A_discount_stays_in_the_first()
    {
        var f = await MovementFixture.CreateAsync();
        var details = f.Simple(100m, f.Card) with { Discount = new(10m, DiscountKind.Coupon) };

        var (_, movements) = Build(f, details, new InstallmentPurchase(2));

        Assert.Equal(10m, movements[0].Discount!.Value);
        Assert.Null(movements[1].Discount);
    }

    [Fact]
    public async Task Ten_years_of_installments_fit_past_the_five_years_of_a_single_movement()
    {
        var f = await MovementFixture.CreateAsync();
        var today = DateTime.UtcNow;

        var (result, movements) = Build(f, f.Simple(12000m, f.Card, today), new InstallmentPurchase(120));

        Assert.True(result.IsSuccess);
        Assert.Equal(120, movements.Count);
        Assert.Equal(today.AddMonths(119), movements[^1].Date);
    }

    [Fact]
    public async Task An_installment_too_far_for_its_number_fails()
    {
        var f = await MovementFixture.CreateAsync();

        var (result, movements) = Build(f, f.Simple(100m, f.Card, DateTime.UtcNow.AddYears(5).AddDays(10)), new InstallmentPurchase(2));

        Assert.Empty(movements);
        Assert.Contains(result.Errors, e => e.Error == FinancialMovementErrorCode.DateCannotBeTooFarInFuture);
    }

    [Fact]
    public async Task Only_a_one_off_expense_in_2_to_120_parts_can_be_split()
    {
        var f = await MovementFixture.CreateAsync();
        var card = f.Simple(100m, f.Card);
        (MovementDetails Details, InstallmentPurchase Plan)[] refused =
        [
            (card, new(1)),
            (card, new(121)),
            (card, new(3, [Row(1, 3, 2, 10m), Row(2, 3, 9, 10m)])),
            (card, new(2, [Row(1, 3, 2, 10m), Row(1, 3, 9, 10m)])),
            (card, new(2, [Row(1, 3, 2, 10m), Row(2, 3, 9, 0m)])),
            (card, new(2, [Row(1, 3, 9, 10m), Row(2, 3, 2, 10m)])),
            (f.Simple(100m, f.Card, sub: f.Salary), new(2)),
            (card with { RecurrenceId = Guid.NewGuid() }, new(2)),
            (f.Simple(0.01m, f.Card), new(2)),
        ];

        foreach (var (details, plan) in refused)
        {
            var (result, movements) = Build(f, details, plan);

            Assert.Empty(movements);
            Assert.Contains(result.Errors, e => e.Error == FinancialMovementErrorCode.InvalidInstallment);
        }
    }

    [Fact]
    public async Task On_another_method_there_is_no_invoice_and_the_following_ones_are_planned()
    {
        var f = await MovementFixture.CreateAsync();

        var (result, movements) = Build(f, f.Simple(100m, f.Debit), new(3));

        Assert.True(result.IsSuccess);
        Assert.All(movements, m => Assert.Null(m.InvoiceMonth));
        Assert.Equal([33.34m, 33.33m, 33.33m], movements.Select(m => m.Value));
        Assert.All(movements.Skip(1), m => Assert.True(m.AutoRealize));
        Assert.All(movements.Skip(1), m => Assert.Equal(MovementStatus.Expected, m.Status));
    }

    [Theory]
    [InlineData(87.50, 12.50, 100, 87.50, 12.50)]
    [InlineData(87.50, 12.50, 33.34, 29.18, 4.16)]
    [InlineData(10, 30, 0.10, 0.02, 0.08)]
    public void Category_lines_keep_their_proportion_in_a_part(double first, double second, double part, double expectedFirst, double expectedSecond)
    {
        var lines = new MovementLineValues[] { new(null!, (decimal)first), new(null!, (decimal)second) };

        var shared = MovementLineValues.Apportion(lines, (decimal)part)!;

        Assert.Equal([(decimal)expectedFirst, (decimal)expectedSecond], shared.Select(x => x.Value));
    }

    [Fact]
    public async Task All_of_them_are_added_together_with_one_event_each()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movements) = Build(f, f.Simple(90m, f.Card), new InstallmentPurchase(3));
        f.Account.ClearEvents();

        var result = f.Account.AddInstallmentPurchase(movements, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, f.Account.Events.Count);
    }
}
