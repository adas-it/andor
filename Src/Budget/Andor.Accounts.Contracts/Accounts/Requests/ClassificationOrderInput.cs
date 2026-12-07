namespace Andor.Accounts.Contracts.Accounts.Requests;

/// <summary>The categories (or subcategories) in the order they should show.</summary>
public record ClassificationOrderInput(IReadOnlyList<Guid> Ids);
