namespace Andor.Accounts.Contracts.Accounts.Requests;

/// <summary>First month the budget is planned for: <paramref name="Month"/> is 1-12.</summary>
public record AccountStartMonthInput(int Year, int Month);
