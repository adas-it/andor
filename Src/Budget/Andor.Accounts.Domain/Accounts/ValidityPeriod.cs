namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// The months in which a category, subcategory or payment method of an account is used (rent until December, the
/// mortgage from January). Both ends are optional and whole months; outside of them the item is not offered for a new
/// movement, and what was already recorded with it stays.
/// </summary>
public static class ValidityPeriod
{
    public static bool Covers(DateOnly? from, DateOnly? to, DateTime date)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        return (from is not { } f || month >= MonthOf(f)) && (to is not { } t || month <= MonthOf(t));
    }

    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);
}
