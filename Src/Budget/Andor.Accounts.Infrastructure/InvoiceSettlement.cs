using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

/// <summary>
/// An invoice is settled when the realized payments made to it add up to what is in it; no payment is tied to the invoice
/// by itself, so a partial or an additional one only changes the balance left.
/// </summary>
internal static class InvoiceSettlement
{
    /// <param name="movements">The live movements of one account.</param>
    public static async Task<IReadOnlySet<InvoicePeriod.Invoice>> SettledAsync(IQueryable<FinancialMovement> movements,
        PaymentMethodId cardId, CancellationToken cancellationToken)
    {
        var card = (PaymentMethodId?)cardId;
        var realized = movements.Where(x => x.Status == MovementStatus.Accomplished && x.InvoiceYear != null && x.InvoiceMonth != null);

        var payments = await realized
            .Where(x => x.InvoiceCardId == card)
            .GroupBy(x => new { Year = x.InvoiceYear!.Value, Month = x.InvoiceMonth!.Value })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(x => x.Value) })
            .ToListAsync(cancellationToken);
        if (payments.Count == 0)
        {
            return new HashSet<InvoicePeriod.Invoice>();
        }

        var entries = await realized
            .Where(x => x.PaymentMethodId == cardId)
            .GroupBy(x => new { Year = x.InvoiceYear!.Value, Month = x.InvoiceMonth!.Value, x.Type })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Type, Total = g.Sum(x => x.Value) })
            .ToListAsync(cancellationToken);
        var totals = entries
            .GroupBy(x => (x.Year, x.Month))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Type == MovementType.MoneyDeposit ? -x.Total : x.Total));

        return payments
            .Where(p => p.Total >= totals.GetValueOrDefault((p.Year, p.Month)))
            .Select(p => new InvoicePeriod.Invoice(p.Year, p.Month))
            .ToHashSet();
    }
}
