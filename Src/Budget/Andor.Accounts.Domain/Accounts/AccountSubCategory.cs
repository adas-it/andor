using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>Links a subcategory to the account; <see cref="DisplayName"/> is the account's name for a template.</summary>
public class AccountSubCategory
{
    public AccountSubCategory()
    {
    }

    public AccountSubCategory(Account account, SubCategory subCategory, int order)
    {
        AccountId = account.Id;
        Account = account;
        SubCategoryId = subCategory.Id;
        SubCategory = subCategory;
        Order = order;
    }

    public AccountId AccountId { get; set; }
    public Account? Account { get; set; }
    public SubCategoryId SubCategoryId { get; set; }
    public SubCategory? SubCategory { get; set; }
    public int Order { get; set; }

    /// <summary>False hides it from the pickers of this account; history and budgets keep it.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>First and last month in which it is used; see <see cref="ValidityPeriod"/>.</summary>
    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }

    public string? DisplayName { get; set; }

    /// <summary>Template only: the account's suggested payment method, when <see cref="HasDefaultPaymentMethodOverride"/>.</summary>
    public PaymentMethodId? DefaultPaymentMethodId { get; set; }

    /// <summary>True when the account chose its own suggestion (possibly none) for a template subcategory.</summary>
    public bool HasDefaultPaymentMethodOverride { get; set; }

    /// <summary>The subcategory; throws when the link was loaded without it.</summary>
    public SubCategory RequiredSubCategory => SubCategory ?? throw new InvalidOperationException("The subcategory link was loaded without its subcategory.");

    public string EffectiveName => DisplayName ?? SubCategory?.Name?.Value ?? string.Empty;

    public PaymentMethodId? EffectiveDefaultPaymentMethodId
        => HasDefaultPaymentMethodOverride ? DefaultPaymentMethodId : SubCategory?.DefaultPaymentMethodId;

    public void SetDefaultPaymentMethodOverride(PaymentMethodId? paymentMethodId)
    {
        if (paymentMethodId == SubCategory?.DefaultPaymentMethodId)
        {
            HasDefaultPaymentMethodOverride = false;
            DefaultPaymentMethodId = null;
            return;
        }

        HasDefaultPaymentMethodOverride = true;
        DefaultPaymentMethodId = paymentMethodId;
    }
}
