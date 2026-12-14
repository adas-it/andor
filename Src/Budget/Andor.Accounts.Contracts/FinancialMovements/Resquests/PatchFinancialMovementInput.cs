namespace Andor.Accounts.Contracts.FinancialMovements.Resquests;

/// <summary>
/// A few fields of a movement, as confirmed in Larito's chat; what is left out stays. <c>Scope</c> (installments):
/// this (default) | following | all.
/// </summary>
public record PatchFinancialMovementInput(
    string? Name = null,
    string? Description = null,
    decimal? Value = null,
    DateOnly? Date = null,
    Guid? SubCategoryId = null,
    string? Scope = null);
