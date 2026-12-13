namespace Andor.Accounts.Contracts.Categories.Response;

public record CategoryOutput
{
    /// <summary>First month in which it is used (<c>yyyy-MM</c>); null when it has no start.</summary>
    public string? ValidFrom { get; init; }

    /// <summary>Last month in which it is used (<c>yyyy-MM</c>); null when it has no end.</summary>
    public string? ValidTo { get; init; }

    public string Id { get; set; } = string.Empty;

    /// <summary>Effective name: the account's override for a template, else the category's.</summary>
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public CategoryTypeOutput Type { get; set; } = new(0, string.Empty);
    public int? Order { get; set; }
    public bool IsTemplate { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Avatar { get; set; }
    public string? Color { get; set; }
    public int SubCategoryCount { get; set; }
}

public record CategoryTypeOutput(int Key, string Name);
