using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.SubCategories;

public class SubCategory : Entity<SubCategoryId>, ISoftDeletableEntity
{
    /// <summary>
    /// The template subcategory "Bank fees" (category "Financial services"): the fee of a card cash advance goes there
    /// (spec transferencias; the existing template is reused, no new one is created).
    /// </summary>
    public const string BankFeesTemplateName = "bank-fees";

    public AccountId? Owner { get; private set; }
    public bool IsTemplate => Owner == null;

    public Name Name { get; private set; }
    public Description Description { get; private set; }
    public CategoryId CategoryId { get; private set; }
    public Category? Category { get; private set; }
    public MovementType Type => RequiredCategory.Type;

    /// <summary>The category; throws when the subcategory was loaded without it.</summary>
    public Category RequiredCategory => Category ?? throw new InvalidOperationException("The subcategory has no category loaded.");

    public PaymentMethodId? DefaultPaymentMethodId { get; private set; }
    public PaymentMethod? DefaultPaymentMethod { get; private set; }
    public bool IsDeleted { get; private set; }

    protected SubCategory()
    {
        Name = Name.Empty;
        Description = Description.Empty;
    }

    private SubCategory(SubCategoryId id, Name name, Description description, Category category, AccountId? owner)
    {
        Id = id;
        Name = name;
        Description = description;
        Category = category;
        CategoryId = category?.Id ?? default;
        Owner = owner;
    }

    public static (DomainResult, SubCategory?) New(
        SubCategoryId id,
        Name name,
        Description description,
        Category category,
        AccountId? owner)
    {
        var entity = new SubCategory(id, name, description, category, owner);
        var result = entity.Validate();

        return result.IsFailure
            ? (result, null)
            : (result, entity);
    }

    public static (DomainResult, SubCategory?) New(
        Name name,
        Description description,
        Category category,
        AccountId? owner)
        => New(SubCategoryId.New(), name, description, category, owner);

    public DomainResult SoftDelete()
    {
        IsDeleted = true;
        return DomainResult.Success();
    }

    public DomainResult Restore()
    {
        IsDeleted = false;
        return DomainResult.Success();
    }

    /// <summary>
    /// The payment method suggested when this subcategory is picked in a movement. Any kind works for income and
    /// expenses (the old payment-method type is discontinued).
    /// </summary>
    public DomainResult SetDefaultPaymentMethod(PaymentMethod? paymentMethod)
    {
        DefaultPaymentMethod = paymentMethod;
        DefaultPaymentMethodId = paymentMethod?.Id;

        return DomainResult.Success();
    }

    /// <summary>Edits a custom subcategory; moving it to another category is decided by the account (same type, room).</summary>
    public DomainResult Update(Name name, Description? description, Category category, PaymentMethod? defaultPaymentMethod)
    {
        var previous = (Name, Description, Category, CategoryId, DefaultPaymentMethod, DefaultPaymentMethodId);
        Name = name;
        Description = description ?? Description.Empty;
        Category = category;
        CategoryId = category?.Id ?? CategoryId;
        DefaultPaymentMethod = defaultPaymentMethod;
        DefaultPaymentMethodId = defaultPaymentMethod?.Id;

        var result = Validate();
        if (result.IsFailure)
        {
            (Name, Description, Category, CategoryId, DefaultPaymentMethod, DefaultPaymentMethodId) = previous;
        }

        return result;
    }

    /// <summary>Drops the suggestion when that payment method is deleted.</summary>
    public void ClearDefaultPaymentMethod(PaymentMethodId paymentMethodId)
    {
        if (DefaultPaymentMethodId == paymentMethodId)
        {
            DefaultPaymentMethod = null;
            DefaultPaymentMethodId = null;
        }
    }

    protected override DomainResult Validate()
    {
        AddNotification(Name.NotNull());
        AddNotification(Category.NotNull());

        return base.Validate();
    }
}
