namespace Andor.Accounts.Contracts;

public record AccountInput(string Name, string CurrencyId, string? Description = null);
