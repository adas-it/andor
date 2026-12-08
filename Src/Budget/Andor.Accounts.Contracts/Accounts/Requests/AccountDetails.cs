namespace Andor.Accounts.Contracts.Accounts.Requests;

public record AccountDetails(string Name, string description, string CurrencyId, string? Country = null);
