using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// One payment of a purchase paid with more than one method; a null value is "the rest" (only the last one). A credit card
/// payment may be in <paramref name="Installments"/> (equal parts, or the bank's own dates and values) and, like any card
/// payment, in a chosen invoice.
/// </summary>
public sealed record SplitPayment(PaymentMethod Method, decimal? Value, InstallmentPurchase? Installments = null,
    InvoicePeriod.Invoice? Invoice = null);

/// <summary>What editing a split purchase did: the movements that stay (changed), the new ones and the ones that left.</summary>
public sealed record SplitEdit(IReadOnlyList<FinancialMovement> Kept, IReadOnlyList<FinancialMovement> Added, IReadOnlyList<FinancialMovement> Removed);

public partial class Account
{
    public const int MaxSplitPayments = 3;

    /// <summary>
    /// A purchase paid with more than one method (a meal card and a credit card, for instance): one movement per payment,
    /// each in its own method (its balance or card invoice), all with the name, date and category of the purchase. The
    /// first one is the purchase and holds the rest as children (the installments of a card payment are movements of the
    /// purchase too). The last payment takes what is left of the total; a discount belongs to the first one. Only a
    /// realized, single, one-off expense.
    /// </summary>
    public (DomainResult Result, IReadOnlyList<FinancialMovement> Movements) BuildSplitPurchase(FinancialMovementId firstId,
        MovementDetails purchase, IReadOnlyList<SplitPayment> payments, Guid userId, DateTime utcNow,
        MovementOrigin origin = MovementOrigin.Manual, string? originDetail = null)
    {
        var values = SplitValues(purchase.Value, payments);
        if (values is null || (purchase.Lines is not { Count: > 0 } && purchase.SubCategory is null) || purchase.Installment is not null ||
            purchase.RecurrenceId is not null || purchase.Type == MovementTypes.MovementType.Transfer)
        {
            return (InvalidSplit(), []);
        }

        var movements = new List<FinancialMovement>(payments.Count);
        for (var index = 0; index < payments.Count; index++)
        {
            var payment = payments[index];
            var part = purchase with
            {
                PaymentMethod = payment.Method,
                Value = values[index],
                Lines = MovementLineValues.Apportion(purchase.Lines, values[index]),
                Invoice = payment.Invoice ?? (index == 0 && purchase.PaymentMethod.Id == payment.Method.Id ? purchase.Invoice : null),
                Discount = index == 0 ? purchase.Discount : null,
            };
            var (made, built) = BuildPayment(index == 0 ? firstId : FinancialMovementId.New(), part, payment.Installments, userId, utcNow,
                origin, originDetail);
            if (made.IsFailure)
            {
                return (made, []);
            }

            foreach (var movement in built)
            {
                // the installments after the first are expected until their date arrives, like any card purchase
                if (movement.Type != MovementTypes.MovementType.MoneySpending ||
                    (movement.Status != MovementStatus.Accomplished && movement.Installment is not { Number: > 1 }))
                {
                    return (InvalidSplit(), []);
                }

                movement.MarkSplit(payments.Count);
                if (movements.Count > 0)
                {
                    movement.AttachTo(movements[0]);
                }

                movements.Add(movement);
            }
        }

        return (DomainResult.Success(), movements);
    }

    /// <summary>One payment of a split purchase: a movement, or the installments of a card payment.</summary>
    private (DomainResult Result, IReadOnlyList<FinancialMovement> Movements) BuildPayment(FinancialMovementId id, MovementDetails part,
        InstallmentPurchase? installments, Guid userId, DateTime utcNow, MovementOrigin origin, string? originDetail)
    {
        if (installments is not null)
        {
            return BuildInstallmentPurchase(id, part, installments, userId, utcNow, origin, originDetail);
        }

        var (created, movement) = FinancialMovement.Create(id, part, this, userId, utcNow, origin, originDetail);
        return movement is null ? (created, []) : (DomainResult.Success(), [movement]);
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

    /// <summary>
    /// Edits a split purchase as a whole: the new version is built like a new purchase, then matched with the movements it
    /// has. The first movement (the root) stays the root; the others stay when they are the same method and installment, are
    /// created when they are new and leave when they are not in the new version (they are not restorable on their own).
    /// </summary>
    public (DomainResult Result, SplitEdit? Edit) EditSplitPurchase(FinancialMovement root, IReadOnlyList<FinancialMovement> children,
        MovementDetails purchase, IReadOnlyList<SplitPayment> payments, Guid userId, DateTime utcNow, LimitValue? monthlyTransactionLimit = null,
        long transactionsInMovementMonth = 0)
    {
        ValidateMember(userId);
        var member = Validate();
        if (member.IsFailure)
        {
            return (member, null);
        }

        if (root is not { IsMultiPayment: true, IsExtraPayment: false, IsDeleted: false })
        {
            return (InvalidSplit(), null);
        }

        var (built, templates) = BuildSplitPurchase(root.Id, purchase, payments, userId, utcNow, root.Origin, root.OriginDetail);
        if (built.IsFailure)
        {
            return (built, null);
        }

        var live = children.Where(c => c.ParentMovementId == root.Id && !c.IsDeleted).ToList();
        var current = live.Prepend(root).ToList();
        foreach (var payment in templates.Where(t => t.Installment is not null).GroupBy(t => t.PaymentMethodId))
        {
            // the installments of a payment that stays keep their group
            if (current.FirstOrDefault(c => c.PaymentMethodId == payment.Key && c.InstallmentGroupId is not null)?.InstallmentGroupId is { } group)
            {
                foreach (var part in payment)
                {
                    part.KeepInstallmentGroup(group);
                }
            }
        }

        var before = current.ToDictionary(c => c.Id, c => (c.Date, c.Type, c.AffectsBalance, c.Value, c.Status, c.PaymentMethodId));
        var unmatched = live.ToList();
        var pairs = new List<(FinancialMovement Existing, FinancialMovement Part)> { (root, templates[0]) };
        var added = new List<FinancialMovement>();
        foreach (var part in templates.Skip(1))
        {
            var match = unmatched.FirstOrDefault(c => c.PaymentMethodId == part.PaymentMethodId && c.InstallmentNumber == part.InstallmentNumber);
            if (match is null)
            {
                added.Add(part);
                continue;
            }

            _ = unmatched.Remove(match);
            pairs.Add((match, part));
        }

        foreach (var (existing, part) in pairs)
        {
            existing.TakeSplitPartFrom(part, userId, utcNow);
        }

        // out of the purchase for good: past the trash window so the purge takes them, and never restorable on their own
        foreach (var gone in unmatched)
        {
            _ = gone.Delete(userId, utcNow.AddDays(-(FinancialMovement.TrashDays + 1)));
        }

        if (added.Count > 0)
        {
            EnsureWithinPlanLimit(EntitlementCatalog.Limits.MonthlyTransactionsMax, monthlyTransactionLimit, transactionsInMovementMonth);
        }

        foreach (var (existing, _) in pairs)
        {
            ValidateMovementParts(existing, before[existing.Id].PaymentMethodId);
        }

        foreach (var movement in added)
        {
            ValidateMovementParts(movement, previousPaymentMethodId: null);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return (result, null);
        }

        foreach (var (existing, _) in pairs)
        {
            var was = before[existing.Id];
            var edited = AccountFinancialMovementEditedDomainEvent.FromAggregator(this, existing, was.Value, was.Status, userId);
            var moved = was.Date.Year != existing.Date.Year || was.Date.Month != existing.Date.Month || was.Type != existing.Type ||
                        was.AffectsBalance != existing.AffectsBalance;
            RaiseDomainEvent(moved
                ? edited with { PreviousDate = was.Date, PreviousType = was.Type.Key, PreviousAffectsBalance = was.AffectsBalance }
                : edited);
        }

        foreach (var movement in added)
        {
            RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, movement, userId));
        }

        foreach (var gone in unmatched)
        {
            RaiseDomainEvent(AccountFinancialMovementRemovedDomainEvent.FromAggregator(this, gone, userId));
        }

        LastUpdate = utcNow;
        return (result, new SplitEdit([.. pairs.Select(p => p.Existing)], added, unmatched));
    }

    /// <summary>Adds the payments of a split purchase in one unit of work, like the installments of a purchase.</summary>
    public DomainResult AddSplitPurchase(IReadOnlyList<FinancialMovement> movements, Guid userId,
        LimitValue? monthlyTransactionLimit = null, long transactionsInMovementMonth = 0)
        => AddInstallmentPurchase(movements, userId, monthlyTransactionLimit, transactionsInMovementMonth);

    private DomainResult InvalidSplit()
    {
        AddNotification("payments", FinancialMovementErrorMessages.InvalidSplitPayment, FinancialMovementErrorCode.InvalidSplitPayment);
        return Validate();
    }
}
