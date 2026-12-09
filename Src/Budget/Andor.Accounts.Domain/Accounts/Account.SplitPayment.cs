using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>One payment of a purchase paid with more than one method; a null value is "the rest" (only the last one).</summary>
public sealed record SplitPayment(PaymentMethod Method, decimal? Value);

public partial class Account
{
    public const int MaxSplitPayments = 3;

    /// <summary>
    /// A purchase paid with more than one method (a meal card and a credit card, for instance): one movement per payment,
    /// each in its own method (its balance or card invoice), all with the name, date and category of the purchase. The
    /// first one is the purchase and holds the rest as children. The last payment takes what is left of the total; a
    /// discount belongs to the first one. Only a realized, single, one-off expense.
    /// </summary>
    public (DomainResult Result, IReadOnlyList<FinancialMovement> Movements) BuildSplitPurchase(FinancialMovementId firstId,
        MovementDetails purchase, IReadOnlyList<SplitPayment> payments, Guid userId, DateTime utcNow,
        MovementOrigin origin = MovementOrigin.Manual, string? originDetail = null)
    {
        var values = SplitValues(purchase.Value, payments);
        if (values is null || purchase.Lines is { Count: > 0 } || purchase.SubCategory is null || purchase.Installment is not null ||
            purchase.RecurrenceId is not null || purchase.Type == MovementTypes.MovementType.Transfer)
        {
            return (InvalidSplit(), []);
        }

        var movements = new List<FinancialMovement>(payments.Count);
        for (var index = 0; index < payments.Count; index++)
        {
            var details = purchase with
            {
                PaymentMethod = payments[index].Method,
                Value = values[index],
                Invoice = index == 0 && purchase.PaymentMethod.Id == payments[0].Method.Id ? purchase.Invoice : null,
                Discount = index == 0 ? purchase.Discount : null,
            };
            var (created, movement) = FinancialMovement.Create(index == 0 ? firstId : FinancialMovementId.New(), details, this, userId,
                utcNow, origin, originDetail);
            if (movement is null)
            {
                return (created, []);
            }

            if (movement.Type != MovementTypes.MovementType.MoneySpending || movement.Status != MovementStatus.Accomplished)
            {
                return (InvalidSplit(), []);
            }

            movement.MarkSplit(payments.Count);
            if (index > 0)
            {
                movement.AttachTo(movements[0]);
            }

            movements.Add(movement);
        }

        return (DomainResult.Success(), movements);
    }

    /// <summary>
    /// The value of each payment: 2 or 3 different methods; every value but the last is positive, in cents and leaves
    /// something for the last, which takes the rest (and, if it states a value, must be equal to it). Null when invalid.
    /// </summary>
    public static IReadOnlyList<decimal>? SplitValues(decimal total, IReadOnlyList<SplitPayment> payments)
    {
        if (payments.Count is < 2 or > MaxSplitPayments || payments.Select(p => p.Method.Id).Distinct().Count() != payments.Count ||
            decimal.Round(total, 2) != total || total <= 0)
        {
            return null;
        }

        var values = new List<decimal>(payments.Count);
        foreach (var payment in payments.Take(payments.Count - 1))
        {
            if (payment.Value is not { } value || value <= 0 || decimal.Round(value, 2) != value)
            {
                return null;
            }

            values.Add(value);
        }

        var rest = total - values.Sum();
        if (rest <= 0 || (payments[^1].Value is { } stated && stated != rest))
        {
            return null;
        }

        values.Add(rest);
        return values;
    }

    /// <summary>Adds the payments of a split purchase in one unit of work; each one counts in the monthly limit.</summary>
    public DomainResult AddSplitPurchase(IReadOnlyList<FinancialMovement> movements, Guid userId,
        LimitValue? monthlyTransactionLimit = null, long transactionsInMovementMonth = 0)
    {
        ValidateMember(userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MonthlyTransactionsMax, monthlyTransactionLimit,
            transactionsInMovementMonth + movements.Count - 1);
        foreach (var movement in movements)
        {
            ValidateMovementParts(movement, previousPaymentMethodId: null);
        }

        var result = Validate();
        if (result.IsSuccess)
        {
            foreach (var movement in movements)
            {
                RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, movement, userId));
            }

            LastUpdate = DateTime.UtcNow;
        }

        return result;
    }

    private DomainResult InvalidSplit()
    {
        AddNotification("payments", FinancialMovementErrorMessages.InvalidSplitPayment, FinancialMovementErrorCode.InvalidSplitPayment);
        return Validate();
    }
}
