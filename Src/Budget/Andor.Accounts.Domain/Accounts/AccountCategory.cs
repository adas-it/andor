using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Categories.ValueObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// Links a category to the account. For a template (shared by every account), the account's own name, icon and color
/// live here as overrides; a custom category is edited on the entity itself.
/// </summary>
public class AccountCategory
{
    public AccountCategory()
    {
    }

    public AccountCategory(Account account, Category category, int order)
    {
        AccountId = account.Id;
        Account = account;
        CategoryId = category.Id;
        Category = category;
        Order = order;
    }

    public AccountId AccountId { get; set; }
    public Account? Account { get; set; }
    public CategoryId CategoryId { get; set; }
    public Category? Category { get; set; }
    public int Order { get; set; }

    /// <summary>False hides it from the pickers of this account; history and budgets keep it.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>First and last month in which it is used; see <see cref="ValidityPeriod"/>.</summary>
    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }

    public string? DisplayName { get; set; }
    public string? Avatar { get; set; }
    public string? Color { get; set; }

    public string EffectiveName => DisplayName ?? Category?.Name?.Value ?? string.Empty;
    public string? EffectiveAvatar => Avatar ?? Category?.Avatar;
    public string? EffectiveColor => Color ?? Category?.Color;
}
