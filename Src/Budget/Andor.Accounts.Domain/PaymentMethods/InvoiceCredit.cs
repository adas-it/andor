namespace Andor.Accounts.Domain.PaymentMethods;

/// <summary>
/// What was paid beyond an invoice of a card stays in the card's favour and is taken off the following invoices until it
/// is used up. Nothing is stored: it is worked out from the invoices and their payments.
/// </summary>
public static class InvoiceCredit
{
    /// <param name="Total">The realized entries of the invoice; negative when its credits are larger than its purchases.</param>
    /// <param name="StatementAmount">The amount the bank states, when typed in.</param>
    /// <param name="Paid">The realized payments made to the invoice.</param>
    public readonly record struct Month(int Year, int Number, decimal Total, decimal? StatementAmount, decimal Paid);

    /// <summary>
    /// What is left over after an invoice. A bank amount above the recorded purchases counts as the invoice: paying it is
    /// not paying too much.
    /// </summary>
    public static decimal ExcessOf(Month month, decimal carried)
        => Math.Max(month.Paid + carried - Math.Max(month.Total, month.StatementAmount ?? month.Total), 0);

    /// <summary>The credit the earlier invoices of a card leave for this one.</summary>
    /// <param name="months">The invoices of one card, in any order; a month with nothing in it can be left out.</param>
    public static decimal Before(IEnumerable<Month> months, int year, int number)
        => months.Where(x => x.Year < year || (x.Year == year && x.Number < number))
            .OrderBy(x => x.Year).ThenBy(x => x.Number)
            .Aggregate(0m, (carried, month) => ExcessOf(month, carried));
}
