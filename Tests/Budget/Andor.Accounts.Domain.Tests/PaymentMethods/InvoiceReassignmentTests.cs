using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Domain.Tests.PaymentMethods;

public class InvoiceReassignmentTests
{
    private static readonly IReadOnlySet<InvoicePeriod.Invoice> NonePaid = new HashSet<InvoicePeriod.Invoice>();

    private static InvoiceReassignment.Purchase Purchase(DateOnly date, int year, int month, MovementInstallment? installment = null)
        => new(Guid.NewGuid(), date, new InvoicePeriod.Invoice(year, month), installment);

    [Fact]
    public void ClosingFrom9To8_APurchaseOnThe9th_GoesToTheNextInvoice()
    {
        var purchase = Purchase(new DateOnly(2026, 11, 9), 2026, 11);

        var moved = InvoiceReassignment.Plan([purchase], NonePaid, 9, 8);

        Assert.Equal(new InvoicePeriod.Invoice(2026, 12), moved[purchase.Id]);
    }

    [Fact]
    public void APurchaseOutsideTheChangedDays_StaysWhereItIs()
    {
        var before = Purchase(new DateOnly(2026, 11, 5), 2026, 11);
        var after = Purchase(new DateOnly(2026, 11, 20), 2026, 12);

        Assert.Empty(InvoiceReassignment.Plan([before, after], NonePaid, 9, 8));
    }

    [Fact]
    public void ClosingLater_APurchaseComesBackToTheOwnMonth()
    {
        var purchase = Purchase(new DateOnly(2026, 11, 9), 2026, 12);

        var moved = InvoiceReassignment.Plan([purchase], NonePaid, 8, 9);

        Assert.Equal(new InvoicePeriod.Invoice(2026, 11), moved[purchase.Id]);
    }

    [Fact]
    public void InstallmentsInARow_MoveTogetherAcrossTheYear()
    {
        var group = Guid.NewGuid();
        var first = Purchase(new DateOnly(2026, 11, 9), 2026, 11, new MovementInstallment(1, 3, group));
        var second = Purchase(new DateOnly(2026, 12, 9), 2026, 12, new MovementInstallment(2, 3, group));
        var third = Purchase(new DateOnly(2027, 1, 9), 2027, 1, new MovementInstallment(3, 3, group));

        var moved = InvoiceReassignment.Plan([first, second, third], NonePaid, 9, 8);

        Assert.Equal(new InvoicePeriod.Invoice(2026, 12), moved[first.Id]);
        Assert.Equal(new InvoicePeriod.Invoice(2027, 1), moved[second.Id]);
        Assert.Equal(new InvoicePeriod.Invoice(2027, 2), moved[third.Id]);
    }

    [Fact]
    public void InstallmentsInARow_FollowTheFirstDate_NotAShortMonth()
    {
        // bought on Jan 31 (closing 30 → February); the 2nd is dated Feb 28 but sits in March
        var group = Guid.NewGuid();
        var first = Purchase(new DateOnly(2027, 1, 31), 2027, 2, new MovementInstallment(1, 2, group));
        var second = Purchase(new DateOnly(2027, 2, 28), 2027, 3, new MovementInstallment(2, 2, group));

        // closing 31: Jan 31 now closes in January
        var moved = InvoiceReassignment.Plan([first, second], NonePaid, 30, 31);

        Assert.Equal(new InvoicePeriod.Invoice(2027, 1), moved[first.Id]);
        Assert.Equal(new InvoicePeriod.Invoice(2027, 2), moved[second.Id]);
    }

    [Fact]
    public void BankPlanInstallments_EachFollowsItsOwnDate()
    {
        var group = Guid.NewGuid();
        var first = Purchase(new DateOnly(2026, 11, 5), 2026, 11, new MovementInstallment(1, 2, group));
        var second = Purchase(new DateOnly(2026, 11, 9), 2026, 11, new MovementInstallment(2, 2, group));

        var moved = InvoiceReassignment.Plan([first, second], NonePaid, 9, 8);

        Assert.False(moved.ContainsKey(first.Id));
        Assert.Equal(new InvoicePeriod.Invoice(2026, 12), moved[second.Id]);
    }

    [Fact]
    public void APaidInvoice_KeepsItsPurchases_AndTakesNoneIn()
    {
        var leaving = Purchase(new DateOnly(2026, 10, 9), 2026, 10);
        var arriving = Purchase(new DateOnly(2026, 11, 9), 2026, 11);
        var paid = new HashSet<InvoicePeriod.Invoice> { new(2026, 10), new(2026, 12) };

        Assert.Empty(InvoiceReassignment.Plan([leaving, arriving], paid, 9, 8));
    }

    [Fact]
    public void PurchasesLeftInTheWrongInvoice_AreFixedByTheNextChange()
    {
        // saved while the card closed on the 9th, then the day was changed to 8 before this fix: the card goes 8 → 9 → 8
        var purchase = Purchase(new DateOnly(2026, 11, 9), 2026, 11);

        Assert.Empty(InvoiceReassignment.Plan([purchase], NonePaid, 8, 9));
        Assert.Equal(new InvoicePeriod.Invoice(2026, 12), InvoiceReassignment.Plan([purchase], NonePaid, 9, 8)[purchase.Id]);
    }

    [Fact]
    public void SameClosingDay_MovesNothing()
        => Assert.Empty(InvoiceReassignment.Plan([Purchase(new DateOnly(2026, 11, 9), 2026, 11)], NonePaid, 9, 9));
}
