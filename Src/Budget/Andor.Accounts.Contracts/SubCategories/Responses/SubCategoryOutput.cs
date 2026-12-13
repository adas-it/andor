using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.PaymentMethods.Responses;

namespace Andor.Accounts.Contracts.SubCategories.Responses;

public record SubCategoryOutput
{
    /// <summary>First month in which it is used (<c>yyyy-MM</c>); null when it has no start.</summary>
    public string? ValidFrom { get; init; }

    /// <summary>Last month in which it is used (<c>yyyy-MM</c>); null when it has no end.</summary>
    public string? ValidTo { get; init; }

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public CategoryOutput Category { get; set; } = new();
    public PaymentMethodOutput? DefaultPaymentMethod { get; set; }
    public int? Order { get; set; }
    public bool IsTemplate { get; set; }
    public bool IsActive { get; set; } = true;
}
