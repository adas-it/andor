namespace Andor.Accounts.Domain.PaymentMethods;

/// <summary>
/// Credit card invoices. An invoice is identified by the <b>month it closes</b>: the September invoice holds the
/// purchases from the day after the August closing up to the September closing, inclusive. A closing day beyond the
/// end of a month is that month's last day. The due date is in the closing month when <c>dueDay &gt; closingDay</c>,
/// otherwise in the following month.
/// </summary>
public static class InvoicePeriod
{
    public readonly record struct Invoice(int Year, int Month)
    {
        public Invoice Next() => Month == 12 ? new(Year + 1, 1) : new(Year, Month + 1);

        public Invoice Previous() => Month == 1 ? new(Year - 1, 12) : new(Year, Month - 1);
    }

    /// <summary>The closing date of the invoice of <paramref name="year"/>/<paramref name="month"/>.</summary>
    public static DateOnly ClosingDate(int year, int month, int closingDay)
        => new(year, month, Math.Min(closingDay, DateTime.DaysInMonth(year, month)));

    /// <summary>The invoice a purchase made on <paramref name="date"/> falls into.</summary>
    public static Invoice ForPurchase(DateOnly date, int closingDay)
    {
        var current = new Invoice(date.Year, date.Month);
        return date <= ClosingDate(date.Year, date.Month, closingDay) ? current : current.Next();
    }

    public static Invoice ForPurchase(DateTime date, int closingDay) => ForPurchase(DateOnly.FromDateTime(date), closingDay);

    /// <summary>First and last purchase day (inclusive) of an invoice.</summary>
    public static (DateOnly From, DateOnly To) Window(int year, int month, int closingDay)
    {
        var previous = new Invoice(year, month).Previous();
        var from = ClosingDate(previous.Year, previous.Month, closingDay).AddDays(1);
        return (from, ClosingDate(year, month, closingDay));
    }

    public static DateOnly DueDate(int year, int month, int closingDay, int dueDay)
    {
        var due = dueDay > closingDay ? new Invoice(year, month) : new Invoice(year, month).Next();
        return new DateOnly(due.Year, due.Month, Math.Min(dueDay, DateTime.DaysInMonth(due.Year, due.Month)));
    }

    /// <summary>The invoice still taking purchases on <paramref name="today"/>.</summary>
    public static Invoice Open(DateOnly today, int closingDay) => ForPurchase(today, closingDay);
}
