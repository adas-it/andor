using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Domain.Visuals;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// Editing and deleting the account's categories, subcategories and payment methods. Templates are shared by every
/// account: they can be renamed, re-iconed or deactivated only for this account (overrides on the link), never
/// deleted. Deleting is a soft delete, blocked while movements use the item.
/// </summary>
public partial class Account
{
    public const int MaxSubCategoriesPerCategory = 20;

    private readonly HashSet<Guid> _modifiedCategories = [];
    private readonly HashSet<Guid> _modifiedSubCategories = [];
    private readonly HashSet<Guid> _modifiedPaymentMethods = [];

    /// <summary>Links and entities changed since the last persist (the repository saves them as Modified).</summary>
    public IReadOnlySet<Guid> ModifiedCategoryIds => _modifiedCategories;

    public IReadOnlySet<Guid> ModifiedSubCategoryIds => _modifiedSubCategories;

    public IReadOnlySet<Guid> ModifiedPaymentMethodIds => _modifiedPaymentMethods;

    public void ClearModifiedClassification()
    {
        _modifiedCategories.Clear();
        _modifiedSubCategories.Clear();
        _modifiedPaymentMethods.Clear();
    }

    private AccountCategory? ActiveCategory(CategoryId id)
        => _categories.FirstOrDefault(x => x.CategoryId == id && x.Category is { IsDeleted: false });

    private AccountSubCategory? ActiveSubCategory(SubCategoryId id)
        => _subCategories.FirstOrDefault(x => x.SubCategoryId == id && x.SubCategory is { IsDeleted: false });

    private AccountPaymentMethod? ActivePaymentMethodLink(PaymentMethodId id)
        => _paymentMethods.FirstOrDefault(x => x.PaymentMethodId == id && x.PaymentMethod is { IsDeleted: false });

    private int SubCategoryCount(CategoryId categoryId)
        => _subCategories.Count(x => x.SubCategory is { IsDeleted: false } s && s.CategoryId == categoryId);

    private bool CategoryNameTaken(string name, MovementType type, CategoryId? except)
        => _categories.Any(x => x.Category is { IsDeleted: false } c && c.Type == type && x.CategoryId != except &&
                                string.Equals(x.EffectiveName, name, StringComparison.OrdinalIgnoreCase));

    private bool SubCategoryNameTaken(string name, CategoryId categoryId, SubCategoryId? except)
        => _subCategories.Any(x => x.SubCategory is { IsDeleted: false } s && s.CategoryId == categoryId &&
                                   x.SubCategoryId != except &&
                                   string.Equals(x.EffectiveName, name, StringComparison.OrdinalIgnoreCase));

    private bool PaymentMethodNameTaken(string name, PaymentMethodId? except)
        => _paymentMethods.Any(x => x.PaymentMethod is { IsDeleted: false } && x.PaymentMethodId != except &&
                                    string.Equals(x.EffectiveName, name, StringComparison.OrdinalIgnoreCase));

    private void ValidateVisuals(string? avatar, string? color)
    {
        if (!string.IsNullOrWhiteSpace(avatar) && !IconKey.IsValid(avatar))
        {
            AddNotification(nameof(Category.Avatar), AccountErrorMessages.InvalidVisuals, AccountErrorCode.InvalidVisuals);
        }

        if (!string.IsNullOrWhiteSpace(color) && !HexColor.IsValid(color))
        {
            AddNotification(nameof(Category.Color), AccountErrorMessages.InvalidVisuals, AccountErrorCode.InvalidVisuals);
        }
    }

    private void Changed(string entity, Guid id, string change, Guid userId, string? nameBefore = null,
        CardClosingDayChange? closingDay = null)
    {
        LastUpdate = DateTime.UtcNow;
        var (prefix, name) = entity switch
        {
            nameof(Category) => ("category", _categories.FirstOrDefault(x => x.CategoryId.Value == id)?.EffectiveName),
            nameof(SubCategory) => ("subcategory", _subCategories.FirstOrDefault(x => x.SubCategoryId.Value == id)?.EffectiveName),
            _ => ("payment_method", _paymentMethods.FirstOrDefault(x => x.PaymentMethodId.Value == id)?.EffectiveName),
        };
        var diffs = new List<AccountEventDiff>();
        if (nameBefore is not null)
        {
            Diff(diffs, "name", nameBefore, name);
        }

        RaiseDomainEvent(AccountClassificationChangedDomainEvent.FromAggregator(this, entity, id, change, userId) with
        {
            ClosingDay = closingDay,
            AccountHistory = History(AccountEventKinds.Categories, $"{prefix}_{change}", userId, name ?? nameBefore, diffs,
                refType: prefix, refId: id),
        });
    }

    // ------------------------------------------------------------------ categories

    /// <summary>Renames / re-icons a category. A template keeps its entity untouched: the values go to the link.</summary>
    public DomainResult UpdateCategory(CategoryId id, Name name, Description? description, string? avatar, string? color, Guid userId)
    {
        ValidateMember(userId);
        var link = ActiveCategory(id);
        if (link is null)
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryNotFound, AccountErrorCode.CategoryNotFound);
            return Validate();
        }

        var nameBefore = link.EffectiveName;

        if (name?.Value is { Length: > 0 } value && CategoryNameTaken(value, link.Category!.Type, id))
        {
            AddNotification(nameof(Name), AccountErrorMessages.CategoryNameAlreadyExists, AccountErrorCode.CategoryNameAlreadyExists);
        }

        ValidateVisuals(avatar, color);
        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var category = link.Category!;
        if (category.IsTemplate)
        {
            link.DisplayName = string.Equals(name!.Value, category.Name.Value, StringComparison.Ordinal) ? null : name.Value;
            link.Avatar = string.IsNullOrWhiteSpace(avatar) ? null : avatar;
            link.Color = string.IsNullOrWhiteSpace(color) ? null : color;
        }
        else
        {
            var updated = category.Update(name!, description, avatar, color);
            if (updated.IsFailure)
            {
                return updated;
            }
        }

        _modifiedCategories.Add(id.Value);
        Changed(nameof(Category), id.Value, "updated", userId, nameBefore);
        return result;
    }

    /// <summary>
    /// Deletes a custom category and its subcategories. <paramref name="movementCount"/> = movements (not deleted)
    /// of any of its subcategories; any of them blocks the delete. So does <paramref name="trashedCount"/> (movements in
    /// the trash), 0 once the person accepted to lose them.
    /// </summary>
    public DomainResult DeleteCategory(CategoryId id, long movementCount, Guid userId, long trashedCount = 0)
    {
        ValidateMember(userId);
        var link = ActiveCategory(id);
        if (link is null)
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryNotFound, AccountErrorCode.CategoryNotFound);
            return Validate();
        }

        if (link.Category!.IsTemplate)
        {
            AddNotification(nameof(Category), AccountErrorMessages.TemplateCannotBeDeleted, AccountErrorCode.TemplateCannotBeDeleted);
        }

        if (movementCount > 0)
        {
            AddNotification(nameof(Category), movementCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                AccountErrorCode.HasMovements);
        }
        else if (trashedCount > 0)
        {
            AddNotification(nameof(Category), trashedCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                AccountErrorCode.HasTrashedMovements);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        _ = link.Category.SoftDelete();
        _modifiedCategories.Add(id.Value);
        foreach (var sub in _subCategories.Where(x => x.SubCategory is { IsDeleted: false } s && s.CategoryId == id))
        {
            _ = sub.RequiredSubCategory.SoftDelete();
            _modifiedSubCategories.Add(sub.SubCategoryId.Value);
        }

        Changed(nameof(Category), id.Value, "deleted", userId);
        return result;
    }

    /// <summary>A deactivated category leaves the pickers, with its subcategories, but stays in history.</summary>
    public DomainResult SetCategoryActive(CategoryId id, bool isActive, Guid userId)
    {
        ValidateMember(userId);
        var link = ActiveCategory(id);
        if (link is null)
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryNotFound, AccountErrorCode.CategoryNotFound);
            return Validate();
        }

        var result = Validate();
        if (result.IsFailure || link.IsActive == isActive)
        {
            return result;
        }

        link.IsActive = isActive;
        _modifiedCategories.Add(id.Value);
        Changed(nameof(Category), id.Value, isActive ? "activated" : "deactivated", userId);
        return result;
    }

    // ------------------------------------------------------------------ subcategories

    /// <summary>
    /// Edits a subcategory. A custom one may move to another category of the same type with room
    /// (<see cref="MaxSubCategoriesPerCategory"/>). For a template only the name and the suggested payment method
    /// change, as overrides on the link.
    /// </summary>
    private void ValidateMove(SubCategory sub, AccountCategory target, CategoryId categoryId)
    {
        if (sub.IsTemplate)
        {
            AddNotification(nameof(categoryId), AccountErrorMessages.TemplateCannotMove, AccountErrorCode.TemplateCannotBeDeleted);
        }

        if (target.Category!.Type != sub.Type)
        {
            AddNotification(nameof(categoryId), AccountErrorMessages.SubCategoryTypeMismatch, AccountErrorCode.SubCategoryTypeMismatch);
        }

        if (SubCategoryCount(categoryId) >= MaxSubCategoriesPerCategory)
        {
            AddNotification(nameof(categoryId), AccountErrorMessages.SubCategoryLimitReached, AccountErrorCode.SubCategoryLimitReached);
        }
    }

    /// <summary>The suggested method: of the account and usable; a deactivated one may only be kept.</summary>
    private PaymentMethod? SuggestedMethod(AccountSubCategory link, PaymentMethodId? defaultPaymentMethodId)
    {
        if (defaultPaymentMethodId is not { } pmId)
        {
            return null;
        }

        var pm = ActivePaymentMethodLink(pmId);
        var unchanged = link.EffectiveDefaultPaymentMethodId == pmId;
        if (pm is null || (!pm.IsActive && !unchanged) || pm.RequiredPaymentMethod.IsLocked)
        {
            AddNotification(nameof(defaultPaymentMethodId), AccountErrorMessages.SubCategoryPaymentMethodNotInAccount,
                AccountErrorCode.SubCategoryPaymentMethodNotInAccount);
            return null;
        }

        return pm.PaymentMethod;
    }

    public DomainResult UpdateSubCategory(SubCategoryId id, Name name, Description? description, CategoryId categoryId,
        PaymentMethodId? defaultPaymentMethodId, Guid userId)
    {
        ValidateMember(userId);
        var link = ActiveSubCategory(id);
        var target = ActiveCategory(categoryId);
        if (link is null || target is null)
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryNotFound, AccountErrorCode.SubCategoryNotFound);
            return Validate();
        }

        var sub = link.RequiredSubCategory;
        var nameBefore = link.EffectiveName;
        var moving = sub.CategoryId != categoryId;

        if (moving)
        {
            ValidateMove(sub, target, categoryId);
        }

        if (name?.Value is { Length: > 0 } value && SubCategoryNameTaken(value, categoryId, id))
        {
            AddNotification(nameof(Name), AccountErrorMessages.SubCategoryNameAlreadyExists, AccountErrorCode.SubCategoryNameAlreadyExists);
        }

        var suggestion = SuggestedMethod(link, defaultPaymentMethodId);

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        if (sub.IsTemplate)
        {
            link.DisplayName = string.Equals(name!.Value, sub.Name.Value, StringComparison.Ordinal) ? null : name.Value;
            link.SetDefaultPaymentMethodOverride(defaultPaymentMethodId);
        }
        else
        {
            var updated = sub.Update(name!, description, target.Category!, suggestion);
            if (updated.IsFailure)
            {
                return updated;
            }
        }

        _modifiedSubCategories.Add(id.Value);
        Changed(nameof(SubCategory), id.Value, "updated", userId, nameBefore);
        return result;
    }

    public DomainResult DeleteSubCategory(SubCategoryId id, long movementCount, Guid userId, long trashedCount = 0)
    {
        ValidateMember(userId);
        var link = ActiveSubCategory(id);
        if (link is null)
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryNotFound, AccountErrorCode.SubCategoryNotFound);
            return Validate();
        }

        if (link.RequiredSubCategory.IsTemplate)
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.TemplateCannotBeDeleted, AccountErrorCode.TemplateCannotBeDeleted);
        }

        if (movementCount > 0)
        {
            AddNotification(nameof(SubCategory), movementCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                AccountErrorCode.HasMovements);
        }
        else if (trashedCount > 0)
        {
            AddNotification(nameof(SubCategory), trashedCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                AccountErrorCode.HasTrashedMovements);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        _ = link.RequiredSubCategory.SoftDelete();
        _modifiedSubCategories.Add(id.Value);
        Changed(nameof(SubCategory), id.Value, "deleted", userId);
        return result;
    }

    /// <summary>A deactivated subcategory leaves the pickers but stays in history.</summary>
    public DomainResult SetSubCategoryActive(SubCategoryId id, bool isActive, Guid userId)
    {
        ValidateMember(userId);
        var link = ActiveSubCategory(id);
        if (link is null)
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryNotFound, AccountErrorCode.SubCategoryNotFound);
            return Validate();
        }

        var result = Validate();
        if (result.IsFailure || link.IsActive == isActive)
        {
            return result;
        }

        link.IsActive = isActive;
        _modifiedSubCategories.Add(id.Value);
        Changed(nameof(SubCategory), id.Value, isActive ? "activated" : "deactivated", userId);
        return result;
    }

    // ------------------------------------------------------------------ payment methods

    /// <summary>
    /// Creates a payment method of the account. <see cref="PaymentMethodKind.InvoicePayment"/> is the system's;
    /// a kind of one country only in its accounts; a card holder must be a member.
    /// </summary>
    public DomainResult CreateCustomPaymentMethod(Name name, Description? description, PaymentMethodKind kind,
        CreditCardDetails? card, string? color, Guid userId, PaymentMethodId? id = null)
    {
        ValidateMember(userId);

        if (!kind.IsSelectable() || !kind.IsAvailableFor(Country))
        {
            AddNotification(nameof(kind), AccountErrorMessages.PaymentMethodKindNotAllowed, AccountErrorCode.PaymentMethodKindNotAllowed);
        }

        if (name?.Value is { Length: > 0 } value && PaymentMethodNameTaken(value, null))
        {
            AddNotification(nameof(Name), AccountErrorMessages.PaymentMethodNameAlreadyExists, AccountErrorCode.PaymentMethodNameAlreadyExists);
        }

        ValidateHolder(card?.HolderUserId);

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var (created, paymentMethod) = PaymentMethod.New(id ?? PaymentMethodId.New(), name!, description ?? Description.Empty,
            kind, Id, card, color);
        if (created.IsFailure)
        {
            return created;
        }

        _paymentMethods.Add(new AccountPaymentMethod(this, paymentMethod!, GetNextOrder(_paymentMethods, x => x.Order)));
        RaiseDomainEvent(AccountPaymentMethodAddedDomainEvent.FromAggregator(this, userId) with
        {
            AccountHistory = History(AccountEventKinds.Categories, "payment_method_" + AccountEventActions.Created, userId,
                paymentMethod!.Name.Value, refType: "payment_method", refId: paymentMethod.Id.Value),
        });
        return DomainResult.Success();
    }

    /// <summary>Edits a payment method. Template → only the name, on the link. The kind never changes.</summary>
    public DomainResult UpdatePaymentMethod(PaymentMethodId id, Name name, Description? description, CreditCardDetails? card,
        string? color, Guid userId)
    {
        ValidateMember(userId);
        var link = ActivePaymentMethodLink(id);
        if (link is null)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodNotFound, AccountErrorCode.PaymentMethodNotFound);
            return Validate();
        }

        var nameBefore = link.EffectiveName;
        if (link.RequiredPaymentMethod.IsLocked)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodLocked, AccountErrorCode.PaymentMethodLocked);
        }

        if (name?.Value is { Length: > 0 } value && PaymentMethodNameTaken(value, id))
        {
            AddNotification(nameof(Name), AccountErrorMessages.PaymentMethodNameAlreadyExists, AccountErrorCode.PaymentMethodNameAlreadyExists);
        }

        if (!link.RequiredPaymentMethod.IsTemplate)
        {
            ValidateHolder(card?.HolderUserId);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var pm = link.RequiredPaymentMethod;
        var closingBefore = pm.ClosingDay;
        if (pm.IsTemplate)
        {
            link.DisplayName = string.Equals(name!.Value, pm.Name.Value, StringComparison.Ordinal) ? null : name.Value;
        }
        else
        {
            var updated = pm.Update(name!, description, card, color);
            if (updated.IsFailure)
            {
                return updated;
            }
        }

        _modifiedPaymentMethods.Add(id.Value);
        Changed(nameof(PaymentMethod), id.Value, "updated", userId, nameBefore,
            closingBefore is { } before && pm.ClosingDay is { } after && before != after ? new CardClosingDayChange(before, after) : null);
        return result;
    }

    /// <summary>A deactivated method leaves the pickers (movements, subcategory suggestion) but stays in history.</summary>
    public DomainResult SetPaymentMethodActive(PaymentMethodId id, bool isActive, Guid userId)
    {
        ValidateMember(userId);
        var link = ActivePaymentMethodLink(id);
        if (link is null)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodNotFound, AccountErrorCode.PaymentMethodNotFound);
            return Validate();
        }

        if (link.RequiredPaymentMethod.IsLocked)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodLocked, AccountErrorCode.PaymentMethodLocked);
        }

        var result = Validate();
        if (result.IsFailure || link.IsActive == isActive)
        {
            return result;
        }

        link.IsActive = isActive;
        _modifiedPaymentMethods.Add(id.Value);
        Changed(nameof(PaymentMethod), id.Value, isActive ? "activated" : "deactivated", userId);
        return result;
    }

    /// <summary>
    /// Deletes a custom payment method nobody uses (<paramref name="usageCount"/> = movements, not deleted). The
    /// subcategories that suggested it lose the suggestion.
    /// </summary>
    public DomainResult DeletePaymentMethod(PaymentMethodId id, long usageCount, Guid userId, long trashedCount = 0)
    {
        ValidateMember(userId);
        var link = ActivePaymentMethodLink(id);
        if (link is null)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodNotFound, AccountErrorCode.PaymentMethodNotFound);
            return Validate();
        }

        if (link.RequiredPaymentMethod.IsLocked)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodLocked, AccountErrorCode.PaymentMethodLocked);
        }
        else if (link.RequiredPaymentMethod.IsTemplate)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.TemplateCannotBeDeleted, AccountErrorCode.TemplateCannotBeDeleted);
        }

        if (usageCount > 0)
        {
            AddNotification(nameof(PaymentMethod), usageCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                AccountErrorCode.HasMovements);
        }
        else if (trashedCount > 0)
        {
            AddNotification(nameof(PaymentMethod), trashedCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                AccountErrorCode.HasTrashedMovements);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        _ = link.RequiredPaymentMethod.SoftDelete();
        _modifiedPaymentMethods.Add(id.Value);

        foreach (var sub in _subCategories.Where(x => x.SubCategory is { IsDeleted: false }))
        {
            var touched = false;
            if (!sub.RequiredSubCategory.IsTemplate && sub.RequiredSubCategory.DefaultPaymentMethodId == id)
            {
                sub.RequiredSubCategory.ClearDefaultPaymentMethod(id);
                touched = true;
            }

            if (sub.HasDefaultPaymentMethodOverride && sub.DefaultPaymentMethodId == id)
            {
                sub.HasDefaultPaymentMethodOverride = sub.RequiredSubCategory.DefaultPaymentMethodId != null;
                sub.DefaultPaymentMethodId = null;
                touched = true;
            }

            if (touched)
            {
                _modifiedSubCategories.Add(sub.SubCategoryId.Value);
            }
        }

        Changed(nameof(PaymentMethod), id.Value, "deleted", userId);
        return result;
    }

    private void ValidateHolder(Guid? holderUserId)
    {
        if (holderUserId is { } holder && _members.All(x => x.UserId != holder))
        {
            AddNotification("holderUserId", AccountErrorMessages.HolderNotMember, AccountErrorCode.HolderNotMember);
        }
    }
}
