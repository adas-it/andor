using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Domain.PaymentMethods;

/// <summary>
/// A card's closing day changed: the invoice each of its purchases falls into, recalculated. A purchase moves by as many
/// invoices as its date moves between the old and the new closing day. An installment purchase without the bank's plan
/// (one installment per invoice, in a row) moves as a whole, by its first installment's date. A purchase whose invoice,
/// before or after, was already paid stays where it is.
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

        var anchors = purchases
            .Where(p => p.Installment is not null)
            .GroupBy(p => p.Installment!.GroupId)
            .Select(g => (GroupId: g.Key, First: InARow(g.ToList())))
            .Where(x => x.First is not null)
            .ToDictionary(x => x.GroupId, x => x.First!.Date);

        foreach (var purchase in purchases)
        {
            var anchor = purchase.Installment is { } installment && anchors.TryGetValue(installment.GroupId, out var first)
                ? first
                : purchase.Date;
            var shift = Index(InvoicePeriod.ForPurchase(anchor, newClosingDay)) - Index(InvoicePeriod.ForPurchase(anchor, oldClosingDay));
            if (shift == 0)
            {
                continue;
            }

            var target = FromIndex(Index(purchase.Invoice) + shift);
            if (paid.Contains(purchase.Invoice) || paid.Contains(target))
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
