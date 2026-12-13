using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>What happened to the cashback credit of a purchase when it was saved.</summary>
public enum CashbackChange
{
    None = 0,
    Created = 1,
    Revised = 2,
    Removed = 3,
}

public sealed record CashbackSync(DomainResult Result, FinancialMovement? Credit, CashbackChange Change);

/// <summary>The money of a cashback arrives later: a planned credit, child of the purchase.</summary>
public partial class Account
{
    /// <summary>
    /// Creates, updates or removes the credit so that it matches the discount of <paramref name="purchase"/>.
    /// <paramref name="credit"/> is the live credit of the purchase, if it has one.
    /// </summary>
    public CashbackSync SyncCashbackCredit(FinancialMovement purchase, FinancialMovement? credit, Guid userId, DateTime utcNow)
    {
        if (purchase.Cashback is not { ExpectedAt: { } expectedAt })
        {
            return credit is null
                ? new CashbackSync(DomainResult.Success(), null, CashbackChange.None)
                : new CashbackSync(RemoveFinancialMovement(credit, userId), credit, CashbackChange.Removed);
        }

        var details = purchase.CashbackCreditDetails(CashbackMethod(purchase), expectedAt, credit, utcNow);
        if (credit is null)
        {
            var (created, added) = FinancialMovement.CreateCashbackCredit(FinancialMovementId.New(), purchase, details, this, userId, utcNow);
            if (added is null)
            {
                return new CashbackSync(created, null, CashbackChange.None);
            }

            // it is part of the purchase: it does not count in the plan's monthly transactions
            var result = AddFinancialMovement(added, userId);
            return new CashbackSync(result, added, CashbackChange.Created);
        }

        if (credit.Matches(details))
        {
            return new CashbackSync(DomainResult.Success(), credit, CashbackChange.None);
        }

        return new CashbackSync(ReviseFinancialMovement(credit, details, userId, utcNow), credit, CashbackChange.Revised);
    }

    /// <summary>
    /// Where the money lands: the method of the purchase, or, for a card purchase (the cashback goes to the balance unless
    /// it was sent to the invoice), the first active transfer, cash or debit method of the account.
    /// </summary>
    private PaymentMethod CashbackMethod(FinancialMovement purchase)
    {
        if (purchase.CashbackOnInvoice && purchase.RequiredPaymentMethod.Kind == PaymentMethodKind.Credit)
        {
            return purchase.RequiredPaymentMethod;
        }

        var active = _paymentMethods.FirstOrDefault(x => x.PaymentMethodId == purchase.PaymentMethodId) is not { IsActive: false } &&
                     PaymentMethodCovers(purchase.PaymentMethodId, purchase.Date);
        if (purchase.RequiredPaymentMethod.Kind != PaymentMethodKind.Credit && active)
        {
            return purchase.RequiredPaymentMethod;
        }

        PaymentMethodKind[] preferred = [PaymentMethodKind.Transfer, PaymentMethodKind.Cash, PaymentMethodKind.Debit];
        return _paymentMethods
            .Where(x => x.IsActive && ValidityPeriod.Covers(x.ValidFrom, x.ValidTo, purchase.Date) && x.PaymentMethod is { Kind: not PaymentMethodKind.Credit and not PaymentMethodKind.InvoicePayment })
            .OrderBy(x => Array.IndexOf(preferred, x.RequiredPaymentMethod.Kind) is var at && at < 0 ? preferred.Length : at)
            .ThenBy(x => x.Order)
            .Select(x => x.RequiredPaymentMethod)
            .FirstOrDefault() ?? purchase.RequiredPaymentMethod;
    }
}
