using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>The fee of a card cash advance is on the same day, card and invoice as the advance.</summary>
public partial class Account
{
    /// <summary>The fee moved to where its advance is.</summary>
    public static MovementDetails FeeFollowing(MovementDetails fee, FinancialMovement advance) => fee with
    {
        Date = advance.Date,
        PaymentMethod = advance.RequiredPaymentMethod,
        Invoice = advance is { InvoiceYear: { } year, InvoiceMonth: { } month } ? new InvoicePeriod.Invoice(year, month) : null,
    };

    /// <summary>An edit of the fee itself cannot move it: only the advance does.</summary>
    public DomainResult ValidateFeeEdit(FinancialMovement fee, MovementDetails details)
    {
        var moved = details.Date.Date != fee.Date.Date || details.PaymentMethod.Id != fee.PaymentMethodId ||
                    (details.Invoice is { } invoice && (invoice.Year != fee.InvoiceYear || invoice.Month != fee.InvoiceMonth));
        if (!fee.IsAdvanceFee || !moved)
        {
            return DomainResult.Success();
        }

        AddNotification(nameof(FinancialMovement.ParentMovementId), FinancialMovementErrorMessages.TransferFeeFollowsAdvance,
            FinancialMovementErrorCode.TransferFeeFollowsAdvance);
        return Validate();
    }
}
