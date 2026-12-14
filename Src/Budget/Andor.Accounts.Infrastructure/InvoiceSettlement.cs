using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

/// <summary>
/// An invoice is settled when the realized payments made to it, with the credit the earlier invoices left, add up to what
/// is in it; no payment is tied to the invoice by itself, so a partial or an additional one only changes the balance left.
/// An invoice with no payment of its own is not settled: it can still receive purchases.
/// </summary>
internal static class InvoiceSettlement
{
    /// <param name="movements">The live movements of one account.</param>
    /// <param name="statements">The bank amounts of the same account.</param>
    public static async Task<IReadOnlySet<InvoicePeriod.Invoice>> SettledAsync(IQueryable<FinancialMovement> movements,
        IQueryable<CardInvoiceStatement> statements, PaymentMethodId cardId, CancellationToken cancellationToken)
    {
        var months = await MonthsAsync(movements, statements, cardId, cancellationToken);

        var settled = new HashSet<InvoicePeriod.Invoice>();
        var carried = 0m;
        foreach (var month in months)
        {
            if (month.Paid > 0 && month.Paid + carried >= month.Total)
            {
                settled.Add(new InvoicePeriod.Invoice(month.Year, month.Number));
            }

            carried = InvoiceCredit.ExcessOf(month, carried);
        }

        return settled;
    }

    /// <summary>Every invoice of a card with something realized in it, paid to it or stated by the bank, oldest first.</summary>
    public static async Task<List<InvoiceCredit.Month>> MonthsAsync(IQueryable<FinancialMovement> movements,
        IQueryable<CardInvoiceStatement> statements, PaymentMethodId cardId, CancellationToken cancellationToken)
    {
        var card = (PaymentMethodId?)cardId;
        var realized = movements.Where(x => x.Status == MovementStatus.Accomplished && x.InvoiceYear != null && x.InvoiceMonth != null);

        var payments = await realized
            .Where(x => x.InvoiceCardId == card)
            .GroupBy(x => new { Year = x.InvoiceYear!.Value, Month = x.InvoiceMonth!.Value })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(x => x.Value) })
            .ToListAsync(cancellationToken);
        // no payment, no credit and nothing settled
        if (payments.Count == 0)
        {
            return [];
        }

        var entries = await realized
            .Where(x => x.PaymentMethodId == cardId)
            .GroupBy(x => new { Year = x.InvoiceYear!.Value, Month = x.InvoiceMonth!.Value, x.Type })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Type, Total = g.Sum(x => x.Value) })
            .ToListAsync(cancellationToken);
        var totals = entries
            .GroupBy(x => (x.Year, x.Month))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Type == MovementType.MoneyDeposit ? -x.Total : x.Total));

        var id = cardId.Value;
        var stated = await statements.Where(x => x.CardId == id)
            .Select(x => new { x.Year, x.Month, x.Amount })
            .ToListAsync(cancellationToken);
        var amounts = stated.ToDictionary(x => (x.Year, x.Month), x => x.Amount);
        var paid = payments.ToDictionary(x => (x.Year, x.Month), x => x.Total);

        return totals.Keys.Union(paid.Keys).Union(amounts.Keys)
            .OrderBy(k => k.Year).ThenBy(k => k.Month)
            .Select(k => new InvoiceCredit.Month(k.Year, k.Month, totals.GetValueOrDefault(k),
                amounts.TryGetValue(k, out var amount) ? amount : null, paid.GetValueOrDefault(k)))
            .ToList();
    }
}
