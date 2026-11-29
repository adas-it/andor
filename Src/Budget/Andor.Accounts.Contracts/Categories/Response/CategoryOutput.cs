namespace Andor.Accounts.Contracts.Categories.Response;

public record CategoryOutput
{
    public string Id { get; set; }

    /// <summary>Effective name: the account's override for a template, else the category's.</summary>
    public string Name { get; set; }
    public string Description { get; set; }
    public CategoryTypeOutput Type { get; set; }
    public int? Order { get; set; }
    public bool IsTemplate { get; set; }
    public string? Avatar { get; set; }
    public string? Color { get; set; }
    public int SubCategoryCount { get; set; }
}

public record CategoryTypeOutput(int Key, string Name);
