using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Domain.FinancialMovements;

/// <summary>
/// <c>CountsInResult</c> (spec transferencias §1, "Predicado único"): whether a movement counts in income, expenses,
/// categories, the budget's actuals, "Gastos" and the month's result. A transfer (card cash advance) never does: it is
/// neither income nor expense. An invoice payment never does either: the card purchases it pays already count.
/// <para>
/// The rule lives here only: <see cref="Counts"/> for what is already in memory (<see cref="FinancialMovement.CountsInResult"/>
/// and the dashboard's projection) and <see cref="CountsInResult(IQueryable{FinancialMovement})"/> for the queries.
/// Balance effects (the account balance, the card invoices) do not use it: a cash advance enters both.
/// </para>
/// </summary>
public static class MovementResult
{
    public static bool Counts(MovementType type, PaymentMethodKind? paymentMethodKind)
        => type != MovementType.Transfer && paymentMethodKind != PaymentMethodKind.InvoicePayment;

    /// <summary>The movements that count in the result, as a query (same rule as <see cref="Counts"/>).</summary>
    public static IQueryable<FinancialMovement> CountsInResult(this IQueryable<FinancialMovement> movements)
        => movements.Where(x => x.Type != MovementType.Transfer &&
                                (x.PaymentMethod == null || x.PaymentMethod.Kind != PaymentMethodKind.InvoicePayment));
}
