using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>One line of the bank's plan: when the installment is paid and how much, interest and taxes included.</summary>
public sealed record InstallmentPlanRow(int Number, DateTime Date, decimal Value, InvoicePeriod.Invoice? Invoice = null);

/// <summary>
/// A purchase in installments, on any payment method: <paramref name="Count"/> equal parts of the value, one a month, or the bank's own
/// <paramref name="Plan"/>. <paramref name="Invoices"/> are the card invoices the person chose, by installment number.
/// </summary>
public sealed record InstallmentPurchase(int Count, IReadOnlyList<InstallmentPlanRow>? Plan = null,
    IReadOnlyDictionary<int, InvoicePeriod.Invoice>? Invoices = null)
{
    public const int MinCount = 2;
    public const int MaxCount = 120;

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
    /// The movements of an installment purchase. Without a plan: one per month from the date of the purchase; with the
    /// bank's plan: its dates and values. On a credit card each one is in an invoice (following ones without a plan, the one
    /// its date falls in with a plan: two may share one). On another method, those still to come are planned and realize
    /// themselves on their date. Lines are shared out over each installment. A discount belongs to the first one (the money
    /// was saved when buying).
    /// </summary>
    public (DomainResult Result, IReadOnlyList<FinancialMovement> Movements) BuildInstallmentPurchase(FinancialMovementId firstId,
        MovementDetails purchase, InstallmentPurchase plan, Guid userId, DateTime utcNow, MovementOrigin origin = MovementOrigin.Manual,
        string? originDetail = null)
    {
        if (!CanBeSplit(purchase, plan))
        {
            return (InvalidInstallments(), []);
        }

        var closingDay = purchase.PaymentMethod.Kind == PaymentMethodKind.Credit ? purchase.PaymentMethod.ClosingDay : null;
        var rows = plan.Plan?.OrderBy(r => r.Number).ToList();
        var values = InstallmentPurchase.Split(purchase.Value, plan.Count);
        InvoicePeriod.Invoice? invoice = closingDay is { } closing ? purchase.Invoice ?? InvoicePeriod.ForPurchase(purchase.Date, closing) : null;
        var groupId = Guid.NewGuid();
        var movements = new List<FinancialMovement>(plan.Count);
        for (var index = 0; index < plan.Count; index++)
        {
            var date = rows?[index].Date ?? purchase.Date.AddMonths(index);
            var value = rows?[index].Value ?? values[index];
            InvoicePeriod.Invoice? computed = closingDay is not { } day ? null : rows is null ? invoice : InvoicePeriod.ForPurchase(date, day);
            var chosen = closingDay is null ? null : ChosenInvoice(plan, index + 1) ?? rows?[index].Invoice;
            var details = purchase with
            {
                Date = date,
                Value = value,
                Lines = MovementLineValues.Apportion(purchase.Lines, value),
                Invoice = chosen ?? computed,
                // without a choice of their own, the following ones only continue the sequence of the first
                InvoiceIsManual = closingDay is null ? null : chosen is null ? index == 0 ? null : false : chosen != computed,
                Installment = new MovementInstallment(index + 1, plan.Count, groupId),
                Discount = index == 0 ? purchase.Discount : null,
            };
            // still to come and not on a card: planned, realized by itself on its day
            if (closingDay is null && index > 0 && DateOnly.FromDateTime(date) > DateOnly.FromDateTime(utcNow))
            {
                details = details with { Status = MovementStatus.Expected, AutoRealize = true };
            }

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
            invoice = invoice?.Next();
        }

        return (DomainResult.Success(), movements);
    }

    private static InvoicePeriod.Invoice? ChosenInvoice(InstallmentPurchase plan, int number)
        => plan.Invoices is { } chosen && chosen.TryGetValue(number, out var invoice) ? invoice : null;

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

    /// <summary>
    /// A change of dates and values of a series: rows of live installments, once each, positive values in cents, and the
    /// series that results still in date order. For the installments of a cash advance, <paramref name="advanced"/> is the
    /// amount advanced after the edit (what they carry of it today when omitted).
    /// </summary>
    public DomainResult ValidatePlanEdit(IReadOnlyList<FinancialMovement> series, IReadOnlyList<InstallmentPlanRow> rows,
        decimal? advanced = null)
    {
        var live = series.ToDictionary(m => m.Installment!.Number, m => new InstallmentPlanRow(m.Installment!.Number, m.Date, m.Value));
        if (rows.Select(r => r.Number).Distinct().Count() != rows.Count || rows.Any(r => !live.ContainsKey(r.Number)))
        {
            return InvalidInstallments();
        }

        foreach (var row in rows)
        {
            live[row.Number] = row;
        }

        var ordered = live.Values.OrderBy(r => r.Number).ToList();
        var valid = ordered.All(r => r.Value > 0 && decimal.Round(r.Value, 2) == r.Value) &&
                    ordered.Zip(ordered.Skip(1)).All(pair => pair.First.Date.Date <= pair.Second.Date.Date) &&
                    // the installments of a cash advance give back at least what they carry of it
                    ordered.Sum(r => r.Value) >= (advanced ?? series.Sum(m => m.PrincipalValue ?? 0));
        return valid ? DomainResult.Success() : InvalidInstallments();
    }

    /// <summary>Only a one-off expense, on any method but an invoice payment, and enough for a cent in each part.</summary>
    private static bool CanBeSplit(MovementDetails purchase, InstallmentPurchase plan)
    {
        if (plan.Count is < InstallmentPurchase.MinCount or > InstallmentPurchase.MaxCount ||
            purchase.PaymentMethod is null or { Kind: PaymentMethodKind.InvoicePayment } ||
            purchase.PaymentMethod is { Kind: PaymentMethodKind.Credit, ClosingDay: null } ||
            (purchase.Lines is not { Count: > 0 } && purchase.SubCategory is null) ||
            // a cashback gives back no more than the purchase
            purchase.Discount is { Kind: FinancialMovements.DiscountKind.Cashback } cashback && cashback.Value > purchase.Value ||
            purchase.Type == MovementTypes.MovementType.Transfer || purchase.RecurrenceId is not null)
        {
            return false;
        }

        return plan.Plan is { } rows
            ? IsValidPlan(rows, plan.Count)
            : purchase.Value >= plan.Count * 0.01m && decimal.Round(purchase.Value, 2) == purchase.Value;
    }

    /// <summary>Numbers 1..N once each, dates that never go back and positive values in cents.</summary>
    private static bool IsValidPlan(IReadOnlyList<InstallmentPlanRow> rows, int count)
    {
        var ordered = rows.OrderBy(r => r.Number).ToList();
        return ordered.Count == count &&
               ordered.Select((r, i) => r.Number == i + 1).All(inPlace => inPlace) &&
               ordered.All(r => r.Value > 0 && decimal.Round(r.Value, 2) == r.Value) &&
               ordered.Zip(ordered.Skip(1)).All(pair => pair.First.Date.Date <= pair.Second.Date.Date);
    }

    private DomainResult InvalidInstallments()
    {
        AddNotification(nameof(FinancialMovement.Installment), FinancialMovementErrorMessages.InvalidInstallment,
            FinancialMovementErrorCode.InvalidInstallment);
        return Validate();
    }
}
