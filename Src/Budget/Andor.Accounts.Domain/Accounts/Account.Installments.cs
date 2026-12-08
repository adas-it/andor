using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// A card purchase in installments: <paramref name="Count"/> equal parts of the value, or the value of each part when the
/// store charges interest.
/// </summary>
public sealed record InstallmentPurchase(int Count, IReadOnlyList<decimal>? Values = null)
{
    public const int MinCount = 2;
    public const int MaxCount = 48;

    /// <summary>Equal parts in cents; what does not divide goes to the first one.</summary>
    public static IReadOnlyList<decimal> Split(decimal total, int count)
    {
        var part = Math.Floor(total * 100 / count) / 100;
        return [total - (part * (count - 1)), .. Enumerable.Repeat(part, count - 1)];
    }
}

public partial class Account
{
    /// <summary>
    /// The movements of an installment purchase: one per month from the date of the purchase, each in the following card
    /// invoice. A discount belongs to the first one (the money was saved when buying).
    /// </summary>
    public (DomainResult Result, IReadOnlyList<FinancialMovement> Movements) BuildInstallmentPurchase(FinancialMovementId firstId,
        MovementDetails purchase, InstallmentPurchase plan, Guid userId, DateTime utcNow, MovementOrigin origin = MovementOrigin.Manual,
        string? originDetail = null)
    {
        if (!CanBeSplit(purchase, plan))
        {
            return (InvalidInstallments(), []);
        }

        var values = plan.Values ?? InstallmentPurchase.Split(purchase.Value, plan.Count);
        var invoice = purchase.Invoice ?? InvoicePeriod.ForPurchase(purchase.Date, purchase.PaymentMethod.ClosingDay!.Value);
        var groupId = Guid.NewGuid();
        var movements = new List<FinancialMovement>(plan.Count);
        for (var index = 0; index < plan.Count; index++)
        {
            var details = purchase with
            {
                Date = purchase.Date.AddMonths(index),
                Value = values[index],
                Invoice = invoice,
                Installment = new MovementInstallment(index + 1, plan.Count, groupId),
                Discount = index == 0 ? purchase.Discount : null,
            };
            var (created, movement) = FinancialMovement.Create(index == 0 ? firstId : FinancialMovementId.New(), details, this, userId,
                utcNow, origin, originDetail);
            if (movement is null)
            {
                return (created, []);
            }

            if (movement.Type != MovementTypes.MovementType.MoneySpending)
            {
                return (InvalidInstallments(), []);
            }

            movements.Add(movement);
            invoice = invoice.Next();
        }

        return (DomainResult.Success(), movements);
    }

    /// <summary>Adds all the installments in one unit of work; the monthly limit is of the month of the purchase.</summary>
    public DomainResult AddInstallmentPurchase(IReadOnlyList<FinancialMovement> installments, Guid userId,
        LimitValue? monthlyTransactionLimit = null, long transactionsInMovementMonth = 0)
    {
        ValidateMember(userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MonthlyTransactionsMax, monthlyTransactionLimit, transactionsInMovementMonth);
        foreach (var movement in installments)
        {
            ValidateMovementParts(movement, previousPaymentMethodId: null);
        }

        var result = Validate();
        if (result.IsSuccess)
        {
            foreach (var movement in installments)
            {
                RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, movement, userId));
            }

            LastUpdate = DateTime.UtcNow;
        }

        return result;
    }

    /// <summary>Only a card expense with one category, and enough for a cent in each part.</summary>
    private static bool CanBeSplit(MovementDetails purchase, InstallmentPurchase plan)
    {
        if (plan.Count is < InstallmentPurchase.MinCount or > InstallmentPurchase.MaxCount ||
            purchase.PaymentMethod is not { Kind: PaymentMethodKind.Credit, ClosingDay: not null } ||
            purchase.Lines is { Count: > 0 } || purchase.SubCategory is null ||
            purchase.Type == MovementTypes.MovementType.Transfer || purchase.RecurrenceId is not null)
        {
            return false;
        }

        return plan.Values is { } values
            ? values.Count == plan.Count && values.All(v => v > 0)
            : purchase.Value >= plan.Count * 0.01m && decimal.Round(purchase.Value, 2) == purchase.Value;
    }

    private DomainResult InvalidInstallments()
    {
        AddNotification(nameof(FinancialMovement.Installment), FinancialMovementErrorMessages.InvalidInstallment,
            FinancialMovementErrorCode.InvalidInstallment);
        return Validate();
    }
}
