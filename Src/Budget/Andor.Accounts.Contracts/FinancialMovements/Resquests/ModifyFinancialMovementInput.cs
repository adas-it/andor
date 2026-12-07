namespace Andor.Accounts.Contracts.FinancialMovements.Resquests;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S2094",
    Justification = "The edit request has the same fields as the base; the type names the contract.")]
public record ModifyFinancialMovementInput : MovementFieldsInput;
