using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Domain.PaymentMethods;

/// <summary>
/// A card's closing day changed: each of its purchases goes to the invoice the new closing day gives its date. An installment
/// purchase without the bank's plan (one installment per invoice, in a row) goes as a whole: the first installment by its
/// date, each following one an invoice later. A purchase whose invoice, before or after, was already paid stays where it is.
/// </summary>
public static class InvoiceReassignment
{
    public sealed record Purchase(Guid Id, DateOnly Date, InvoicePeriod.Invoice Invoice, MovementInstallment? Installment);

    /// <summary>The new invoice of each purchase that moves.</summary>
    public static IReadOnlyDictionary<Guid, InvoicePeriod.Invoice> Plan(IReadOnlyCollection<Purchase> purchases,
        IReadOnlySet<InvoicePeriod.Invoice> paid, int oldClosingDay, int newClosingDay)
    {
        var moved = new Dictionary<Guid, InvoicePeriod.Invoice>();
        if (oldClosingDay == newClosingDay)
        {
            return moved;
        }

        var firsts = purchases
            .Where(p => p.Installment is not null)
            .GroupBy(p => p.Installment!.GroupId)
            .Select(g => (GroupId: g.Key, First: InARow(g.ToList())))
            .Where(x => x.First is not null)
            .ToDictionary(x => x.GroupId, x => x.First!);

        foreach (var purchase in purchases)
        {
            var target = purchase.Installment is { } installment && firsts.TryGetValue(installment.GroupId, out var first)
                ? FromIndex(Index(InvoicePeriod.ForPurchase(first.Date, newClosingDay)) + installment.Number - 1)
                : InvoicePeriod.ForPurchase(purchase.Date, newClosingDay);
            if (target == purchase.Invoice || paid.Contains(purchase.Invoice) || paid.Contains(target))
            {
                continue;
            }

            moved[purchase.Id] = target;
        }

        return moved;
    }

    /// <summary>The first installment, when the group has one installment per invoice in a row (no bank plan).</summary>
    private static Purchase? InARow(IReadOnlyList<Purchase> group)
    {
        var first = group.FirstOrDefault(p => p.Installment!.Number == 1);
        if (first is null)
        {
            return null;
        }

        return group.All(p => Index(p.Invoice) == Index(first.Invoice) + p.Installment!.Number - 1) ? first : null;
    }

    private static int Index(InvoicePeriod.Invoice invoice) => (invoice.Year * 12) + invoice.Month - 1;

    private static InvoicePeriod.Invoice FromIndex(int index) => new(index / 12, (index % 12) + 1);
}
