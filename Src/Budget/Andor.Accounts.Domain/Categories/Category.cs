using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.Errors;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.Visuals;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Categories;

public class Category : Entity<CategoryId>, ISoftDeletableEntity
{
    public static readonly Category Empty = new Category();
    public AccountId? Owner { get; private set; }
    public bool IsTemplate => Owner == null;

    public Name Name { get; private set; }
    public Description? Description { get; private set; }
    public MovementType Type { get; init; }

    /// <summary>Icon key (<c>ShoppingCart</c>, or an old picker key such as <c>local_grocery_store</c>). Optional.</summary>
    public string? Avatar { get; private set; }

    /// <summary><c>#RRGGBB</c>. Optional.</summary>
    public string? Color { get; private set; }
    public ICollection<SubCategory> SubCategories { get; private set; }
    public bool IsDeleted { get; private set; }

    protected Category()
    {
        Id = CategoryId.Empty;
        Owner = null;
        Name = Name.Empty;
        Description = null;
        SubCategories = [];
        Type = MovementType.Undefined;
    }

    private Category(CategoryId id, Name name, Description? description, MovementType type, AccountId? owner)
    {
        Id = id;
        Name = name;
        Description = description;
        Type = type;
        Owner = owner;
        SubCategories = [];
        Type = type;
    }

    public static (DomainResult, Category?) New(
        CategoryId id,
        Name name,
        Description description,
        MovementType type,
        AccountId? owner,
        string? avatar = null,
        string? color = null)
    {
        var entity = new Category(id, name, description, type, owner)
        {
            Avatar = string.IsNullOrWhiteSpace(avatar) ? null : avatar,
            Color = string.IsNullOrWhiteSpace(color) ? null : color,
        };
        var result = entity.Validate();

        return result.IsFailure
            ? (result, null)
            : (result, entity);
    }

    public static (DomainResult, Category?) New(
        Name name,
        Description description,
        MovementType type,
        AccountId? owner,
        string? avatar = null,
        string? color = null)
        => New(CategoryId.New(), name, description, type, owner, avatar, color);

    /// <summary>Edits a custom category. The type never changes after creation.</summary>
    public DomainResult Update(Name name, Description? description, string? avatar, string? color)
    {
        var previous = (Name, Description, Avatar, Color);
        Name = name;
        Description = description ?? Description.Empty;
        Avatar = string.IsNullOrWhiteSpace(avatar) ? null : avatar;
        Color = string.IsNullOrWhiteSpace(color) ? null : color;

        var result = Validate();
        if (result.IsFailure)
        {
            (Name, Description, Avatar, Color) = previous;
        }

        return result;
    }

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

    protected override DomainResult Validate()
    {
        AddNotification(Name.NotNull());

        if (Type == MovementType.Undefined)
        {
            AddNotification(nameof(Type),
                CategoryErrorMessages.MovementTypeCannotBeUndefined,
                CategoryErrorCode.MovementTypeCannotBeUndefined);
        }

        if (Avatar != null && !IconKey.IsValid(Avatar))
        {
            AddNotification(nameof(Avatar), CategoryErrorMessages.InvalidAvatar, CategoryErrorCode.InvalidAvatar);
        }

        if (Color != null && !HexColor.IsValid(Color))
        {
            AddNotification(nameof(Color), CategoryErrorMessages.InvalidColor, CategoryErrorCode.InvalidColor);
        }

        return base.Validate();
    }

    public bool IsEmpty()
    {
        return Id == CategoryId.Empty;
    }

    public static bool IsNullOrEmpty(Category? category)
    {
        return category is null ||
               category.IsEmpty();
    }
}
