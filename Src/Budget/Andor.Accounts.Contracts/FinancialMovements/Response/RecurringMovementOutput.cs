namespace Andor.Accounts.Contracts.FinancialMovements.Response;

/// <summary>A "Repeat every month" template. Months as <c>yyyy-MM</c>.</summary>
public record RecurringMovementOutput(
    string Id,
    string Name,
    string? Description,
    decimal Value,
    int DayOfMonth,
    string StartMonth,
    string? EndMonth,
    bool IsActive,
    string PaymentMethodId,
    string? InvoiceCardId,
    string? SubCategoryId,
    IReadOnlyList<RecurringLineOutput> Lines,
    MovementRepeatOutput? Repeat = null);

public record RecurringLineOutput(string SubCategoryId, decimal Value, string? Description);

/// <summary>Autocomplete of the name (<c>name-suggestions</c>): the latest movement with that name is the template.</summary>
public record NameSuggestionOutput(string Name, int Count, int DayOfMonth, DateTime LastDate, FinancialMovementOutput Template);
