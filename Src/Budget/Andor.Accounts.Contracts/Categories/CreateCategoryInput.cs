namespace Andor.Accounts.Contracts.Categories;

/// <summary>Body of the category and subcategory <c>PATCH .../active</c>.</summary>
public record SetClassificationActiveInput(bool IsActive);

/// <summary>Months as <c>yyyy-MM</c>; null leaves that end open.</summary>
public record SetClassificationPeriodInput(string? From, string? To);

public record CreateCategoryInput
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int TypeId { get; set; }

    /// <summary>Icon key (<c>ShoppingCart</c>, <c>Home</c>, …). Optional.</summary>
    public string? Avatar { get; set; }

    /// <summary><c>#RRGGBB</c>. Optional.</summary>
    public string? Color { get; set; }
}

/// <summary>The type never changes after creation. A template gets the values as overrides for this account.</summary>
public record UpdateCategoryInput
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Avatar { get; set; }
    public string? Color { get; set; }
}
