using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Domain.Tests.PaymentMethods;

public class InvoicePeriodTests
{
    [Theory]
    [InlineData(17, 9)]  // before the closing day
    [InlineData(18, 9)]  // on the closing day: still this invoice
    [InlineData(19, 10)] // after: next invoice
    public void ForPurchase_ClosingOn18(int day, int expectedMonth)
    {
        var invoice = InvoicePeriod.ForPurchase(new DateOnly(2026, 9, day), closingDay: 18);

        Assert.Equal(new InvoicePeriod.Invoice(2026, expectedMonth), invoice);
    }

    [Fact]
    public void ForPurchase_AfterDecemberClosing_GoesToJanuary()
        => Assert.Equal(new InvoicePeriod.Invoice(2027, 1), InvoicePeriod.ForPurchase(new DateOnly(2026, 12, 20), 18));

    [Fact]
    public void ClosingDayBeyondTheMonth_IsItsLastDay()
    {
        Assert.Equal(new DateOnly(2026, 9, 30), InvoicePeriod.ClosingDate(2026, 9, 31));
        Assert.Equal(new DateOnly(2026, 2, 28), InvoicePeriod.ClosingDate(2026, 2, 31));
        Assert.Equal(new InvoicePeriod.Invoice(2026, 9), InvoicePeriod.ForPurchase(new DateOnly(2026, 9, 30), 31));
        Assert.Equal(new InvoicePeriod.Invoice(2026, 10), InvoicePeriod.ForPurchase(new DateOnly(2026, 10, 1), 31));
    }

    [Fact]
    public void Window_GoesFromTheDayAfterThePreviousClosing()
    {
        var (from, to) = InvoicePeriod.Window(2026, 9, 18);

        Assert.Equal(new DateOnly(2026, 8, 19), from);
        Assert.Equal(new DateOnly(2026, 9, 18), to);
    }

    [Fact]
    public void Window_WithShortPreviousMonth()
    {
        var (from, to) = InvoicePeriod.Window(2026, 3, 30);

        Assert.Equal(new DateOnly(2026, 3, 1), from); // February closed on the 28th
        Assert.Equal(new DateOnly(2026, 3, 30), to);
    }

    [Theory]
    [InlineData(18, 25, 2026, 9, 25)]  // due after closing: same month
    [InlineData(25, 5, 2026, 10, 5)]   // due before closing: next month
    [InlineData(10, 10, 2026, 10, 10)] // same day: next month
    public void DueDate(int closing, int due, int year, int month, int day)
        => Assert.Equal(new DateOnly(year, month, day), InvoicePeriod.DueDate(2026, 9, closing, due));
}
