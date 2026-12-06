namespace Andor.Accounts.Domain.FinancialMovements;

/// <summary>What a <see cref="MovementTypes.MovementType.Transfer"/> movement is (spec transferencias). Set on creation, never changed.</summary>
public enum TransferKind
{
    /// <summary>
    /// Card cash advance: the money enters the account balance and the debt goes to the card's invoice. Neither income
    /// nor expense; its fee is a separate expense (a child movement).
    /// </summary>
    CardCashAdvance = 1,
}
