namespace Andor.Accounts.Contracts.SubCategories;

public record CreateSubCategoryInput
{
    public string Name { get; set; } = string.Empty;
    /// <summary>Optional: the budget screen only asks for the name.</summary>
    public string? Description { get; set; }
    public Guid CategoryId { get; set; }
    public Guid? DefaultPaymentMethodId { get; set; }
}

public record UpdateSubCategoryInput
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid CategoryId { get; set; }
    public Guid? DefaultPaymentMethodId { get; set; }
}
