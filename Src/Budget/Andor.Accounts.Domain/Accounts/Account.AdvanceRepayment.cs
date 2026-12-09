using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// A card cash advance repaid in installments: the money enters the balance once, and the card invoices get the
/// installments instead of the advance. What they add up to above the amount advanced is a fee.
/// </summary>
public partial class Account
{
    /// <summary>
    /// The installments of an advance: card expenses in bank fees, each carrying the part of the advance it gives back
    /// (only the rest counts as spending). Without a plan: equal parts of the advance, one a month, with no fee.
    /// </summary>
    public (DomainResult Result, IReadOnlyList<FinancialMovement> Movements) BuildAdvanceRepayment(FinancialMovement advance,
        InstallmentPurchase plan, SubCategories.SubCategory bankFees, Guid userId, DateTime utcNow,
        MovementOrigin origin = MovementOrigin.Manual, string? originDetail = null)
    {
        var rows = plan.Plan?.OrderBy(r => r.Number).ToList();
        if (!advance.IsRepaidInInstallments || advance.PaymentMethod is not { ClosingDay: { } closingDay } card ||
            plan.Count is < InstallmentPurchase.MinCount or > InstallmentPurchase.MaxCount ||
            (rows is null ? advance.Value < plan.Count * 0.01m : !IsValidPlan(rows, plan.Count) || rows.Sum(r => r.Value) < advance.Value))
        {
            return (InvalidInstallments(), []);
        }

        var values = rows?.Select(r => r.Value).ToList() ?? InstallmentPurchase.Split(advance.Value, plan.Count);
        var principals = Principals(advance.Value, values);
        var invoice = InvoicePeriod.ForPurchase(advance.Date, closingDay);
        var groupId = Guid.NewGuid();
        var movements = new List<FinancialMovement>(plan.Count);
        for (var index = 0; index < plan.Count; index++)
        {
            var date = rows?[index].Date ?? advance.Date.AddMonths(index);
            var details = new MovementDetails(date, advance.Name, null, values[index], card, null, SubCategory: bankFees,
                Invoice: rows is null ? invoice : InvoicePeriod.ForPurchase(date, closingDay),
                Installment: new MovementInstallment(index + 1, plan.Count, groupId), Principal: principals[index]);
            var (created, movement) = FinancialMovement.Create(FinancialMovements.ValueObjects.FinancialMovementId.New(), details, this, userId, utcNow,
                origin, originDetail);
            if (movement is null)
            {
                return (created, []);
            }

            movements.Add(movement);
            invoice = invoice.Next();
        }

        return (DomainResult.Success(), movements);
    }

    /// <summary>The installments of an advance recorded before: attached to it and added in one unit of work.</summary>
    public DomainResult AddAdvanceRepayments(FinancialMovement advance, IReadOnlyList<FinancialMovement> repayments, Guid userId,
        LimitValue? monthlyTransactionLimit = null, long transactionsInMovementMonth = 0)
    {
        ValidateMember(userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MonthlyTransactionsMax, monthlyTransactionLimit, transactionsInMovementMonth);
        foreach (var repayment in repayments)
        {
            repayment.AttachTo(advance);
            ValidateMovementParts(repayment, previousPaymentMethodId: null);
        }

        var result = Validate();
        if (result.IsSuccess)
        {
            foreach (var repayment in repayments)
            {
                RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, repayment, userId));
            }

            LastUpdate = DateTime.UtcNow;
        }

        return result;
    }

    /// <summary>The advance shared out in proportion to each installment, in cents, never more than the installment.</summary>
    public static IReadOnlyList<decimal> Principals(decimal advanced, IReadOnlyList<decimal> values)
    {
        var total = values.Sum();
        var principals = values.Select(v => Math.Floor(advanced * v / total * 100) / 100).ToArray();
        var cents = (int)((advanced - principals.Sum()) * 100);
        for (var index = principals.Length - 1; cents > 0 && index >= 0; index--)
        {
            if (principals[index] < values[index])
            {
                principals[index] += 0.01m;
                cents--;
            }
        }

        return principals;
    }
}
