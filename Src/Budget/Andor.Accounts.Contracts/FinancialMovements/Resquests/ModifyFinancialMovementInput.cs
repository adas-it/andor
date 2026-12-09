namespace Andor.Accounts.Contracts.FinancialMovements.Resquests;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S2094",
    Justification = "The edit request has the same fields as the base; the type names the contract.")]
public record ModifyFinancialMovementInput : MovementFieldsInput
{
    /// <summary>
    /// Installments only: the dates and values of the series, saved with this edit. Rows not sent stay as they are; the
    /// row of the edited movement replaces its <c>date</c> and <c>value</c>.
    /// </summary>
    public List<MovementInstallmentRowInput>? Plan { get; init; }

    /// <summary>
    /// A single card expense or a card cash advance that is not in installments yet: turns it into <c>count</c> installments
    /// (the edited movement is the first one). Refused for anything else.
    /// </summary>
    public MovementInstallmentsInput? Installments { get; init; }

    /// <summary>
    /// Card cash advance only: absent keeps the fee as it is, a value sets it (creating it when there is none) and zero
    /// removes it.
    /// </summary>
    public MovementFeeInput? Fee { get; init; }

    /// <summary>
    /// A purchase paid with more than one method: all its payments after the edit (2 or 3, the last may leave the value out).
    /// The purchase is edited at once, from its first movement; the movements of the payments that stay are kept.
    /// </summary>
    public List<MovementPaymentInput>? Payments { get; init; }
}
