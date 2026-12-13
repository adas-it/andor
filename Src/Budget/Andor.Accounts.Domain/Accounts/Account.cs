using Andor.Authorizations.Domain.Entitlements;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Domain.Users;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// Represents a financial account aggregate root that manages categories, subcategories, 
/// payment methods, members, invites, and financial movements.
/// </summary>
public partial class Account : AggregateRoot<AccountId>, ISoftDeletableEntity
{
    /// <summary>
    /// Gets the account name.
    /// </summary>
    public Name Name
    {
        get;
        private set;
    }

    /// <summary>
    /// Gets the account description.
    /// </summary>
    public Description? Description
    {
        get; private set;
    }

    /// <summary>
    /// Gets the account currency.
    /// </summary>
    public Currency Currency
    {
        get; private set;
    }

    /// <summary>The account's country (<see cref="Countries"/>): picks its payment methods and local category names.</summary>
    public string Country
    {
        get; private set;
    } = Countries.Other;

    /// <summary>
    /// Gets a value indicating whether the account is softly deleted.
    /// </summary>
    public bool IsDeleted
    {
        get; private set;
    }

    public DateTime LastUpdate
    {
        get; private set;
    }

    /// <summary>Year of the first month the budget is planned for (chosen at onboarding). Null until chosen.</summary>
    public Year? StartYear
    {
        get; private set;
    }

    /// <summary>The first month the budget is planned for, together with <see cref="StartYear"/>. Null until chosen.</summary>
    public Month? StartMonth
    {
        get; private set;
    }

    /// <summary>
    /// The paying user whose plan applies to this budget (ADR-0010): its creator. Every member shares that plan's
    /// features and limits.
    /// </summary>
    public Guid BillingOwnerUserId
    {
        get; private set;
    }

    /// <summary>
    /// Gets the read-only collection of categories associated with this account.
    /// </summary>
    public IReadOnlyCollection<AccountCategory> Categories => [.. _categories];
    private ICollection<AccountCategory> _categories;

    /// <summary>
    /// Gets the read-only collection of subcategories associated with this account.
    /// </summary>
    public IReadOnlyCollection<AccountSubCategory> SubCategories => [.. _subCategories];
    private ICollection<AccountSubCategory> _subCategories;

    /// <summary>
    /// Gets the read-only collection of payment methods associated with this account.
    /// </summary>
    public IReadOnlyCollection<AccountPaymentMethod> PaymentMethods => [.. _paymentMethods];
    private ICollection<AccountPaymentMethod> _paymentMethods;

    /// <summary>
    /// Gets the read-only collection of members (users) associated with this account.
    /// </summary>
    public IReadOnlyCollection<AccountUser> Members => [.. _members];
    private ICollection<AccountUser> _members;

    /// <summary>
    /// Gets the read-only collection of pending invites for this account.
    /// </summary>
    public IReadOnlyCollection<Invite> Invites => [.. _invites];
    private ICollection<Invite> _invites;

    protected Account()
    {
        Id = AccountId.New();
        Name = Name.Empty;
        Description = null;
        Currency = Currency.Empty;
        _categories = [];
        _subCategories = [];
        _paymentMethods = [];
        _members = [];
        _invites = [];
    }

    private Account(AccountId accountId, Name name, Description description, Currency currency,
        bool isDeleted)
    {
        Id = accountId;
        Name = name;
        Description = description;
        IsDeleted = isDeleted;
        Currency = currency;

        _categories = [];
        _subCategories = [];
        _paymentMethods = [];
        _members = [];
        _invites = [];
    }

    /// <summary>
    /// Creates a new account asynchronously with the specified properties.
    /// The creating user is automatically added as an Owner.
    /// </summary>
    /// <param name="accountId">The unique identifier for the account.</param>
    /// <param name="name">The account name.</param>
    /// <param name="description">The account description.</param>
    /// <param name="currency">The account currency.</param>
    /// <param name="userId">The ID of the user creating the account (will be added as Owner).</param>
    /// <param name="validator">The account validator for business rule validation.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A tuple containing the domain result and the created account (null if validation fails).</returns>
    public static async Task<(DomainResult, Account?)> NewAsync(
        AccountId accountId,
        Name name,
        Description description,
        Currency currency,
        Guid userId,
        IAccountValidator validator,
        CancellationToken cancellationToken,
        LimitValue? budgetLimit = null,
        long billingOwnerBudgets = 0,
        string? country = null)
    {
        var entity = new Account(accountId, name, description, currency, false)
        {
            Country = Countries.Normalize(country) ?? Countries.FromCurrency(currency?.Iso),
        };

        entity._members.Add(new AccountUser(entity, new User() { Id = userId }, PermissionType.Owner, 1));
        entity.BillingOwnerUserId = userId;
        entity.EnsureWithinPlanLimit(EntitlementCatalog.Limits.BudgetsMax, budgetLimit, billingOwnerBudgets);

        var result = await entity.ValidateAsync(validator, cancellationToken);

        if (result.IsSuccess)
        {
            entity.RaiseDomainEvent(AccountCreatedDomainEvent.FromAggregator(entity, userId) with
            {
                AccountHistory = History(AccountEventKinds.Account, AccountEventActions.Created, userId, entity.Name?.Value),
            });
        }

        return (result, result.IsSuccess ? entity : null);
    }

    public async Task<DomainResult> UpdateAccountDetailsAsync(Name name, Description description, Currency currency, Guid userId,
        IAccountValidator accountValidator, CancellationToken cancellationToken, string? country = null,
        IReadOnlyCollection<PaymentMethod>? templatePaymentMethods = null)
    {
        ValidateMember(userId);

        var notifications = await accountValidator.ValidateUpdateAsync(this, name, description,
           currency, cancellationToken);

        AddNotification(notifications);

        var result = Validate();

        if (result.IsFailure)
        {
            return result;
        }

        var diffs = new List<AccountEventDiff>();
        Diff(diffs, "name", Name?.Value, name.Value);
        Diff(diffs, "currency", Currency?.Iso, currency.Iso);
        Diff(diffs, "description", Description?.Value, description?.Value);
        var newCountry = Countries.Normalize(country) ?? Country;
        Diff(diffs, "country", Country, newCountry);

        if (newCountry != Country)
        {
            AddCountryPaymentMethods(newCountry, templatePaymentMethods ?? []);
        }

        Country = newCountry;
        Name = name;
        Description = description;
        Currency = currency;
        LastUpdate = DateTime.UtcNow;

        RaiseDomainEvent(AccountDetailsUpdatedDomainEvent.FromAggregator(this, userId) with
        {
            AccountHistory = diffs.Count > 0
                ? History(AccountEventKinds.Account, AccountEventActions.Updated, userId, Name?.Value, diffs)
                : null,
        });

        return result;
    }

    /// <summary>
    /// Links the payment methods that exist only in the new country. The ones of the previous country stay linked
    /// (past movements use them) and are reported as unavailable. Part of the account update: no event of its own.
    /// </summary>
    private void AddCountryPaymentMethods(string country, IReadOnlyCollection<PaymentMethod> templates)
    {
        foreach (var template in templates.Where(x => x.IsTemplate && !x.IsDeleted && x.Kind.CountryOf() == country
                     && _paymentMethods.All(link => link.PaymentMethodId != x.Id)))
        {
            _paymentMethods.Add(new AccountPaymentMethod(this, template, GetNextOrder(_paymentMethods, x => x.Order)));
        }
    }

    /// <summary>
    /// Sets the first month the budget is planned for. Any member may call it; the role permission matrix (ADR-0010,
    /// <c>budgets.edit</c>) decides the rest. Out-of-range values are reported as notifications, never thrown.
    /// </summary>
    public DomainResult SetStartMonth(int year, int month, Guid userId)
    {
        ValidateMember(userId);

        if (month is < 1 or > 12)
        {
            AddNotification(nameof(StartMonth), AccountErrorMessages.InvalidStartMonth, AccountErrorCode.InvalidStartMonth);
        }

        if (year < MinimumStartYear || year > DateTime.UtcNow.Year + 1)
        {
            AddNotification(nameof(StartYear), AccountErrorMessages.InvalidStartMonth, AccountErrorCode.InvalidStartMonth);
        }

        var result = Validate();

        if (result.IsFailure)
        {
            return result;
        }

        StartYear = Year.Load(year);
        StartMonth = Month.Load(month);
        LastUpdate = DateTime.UtcNow;

        RaiseDomainEvent(AccountStartMonthSetDomainEvent.FromAggregator(this, userId));

        return result;
    }

    private const int MinimumStartYear = 2000;

    /// <summary>
    /// Adds a template category to the account. Template categories are predefined categories
    /// that can be shared across multiple accounts.
    /// </summary>
    /// <param name="category">The template category to add. Must be a template (Owner is null) and not deleted.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult AddTemplateCategory(Category category, Guid userId)
    {
        ValidateMember(userId);

        if (Category.IsNullOrEmpty(category))
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryCannotBeNull, AccountErrorCode.CategoryCannotBeNull);
        }

        if (category is { IsTemplate: false })
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryMustBeTemplate, AccountErrorCode.CategoryMustBeTemplate);
        }

        if (category is { IsDeleted: false } && _categories.Any(x => x.CategoryId == category.Id))
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryAlreadyAdded, AccountErrorCode.CategoryAlreadyAdded);
        }

        if (category is { IsDeleted: true })
        {
            AddNotification(nameof(Category), AccountErrorMessages.CannotAddDeletedCategory, AccountErrorCode.CannotAddDeletedCategory);
        }

        var result = Validate();

        if (!result.IsSuccess)
            return result;

        var nextOrder = GetNextOrder(_categories, x => x.Order);

        _categories.Add(new AccountCategory(this, category, nextOrder));

        RaiseDomainEvent(AccountCategoryAddedDomainEvent.FromAggregator(this, userId));

        return result;
    }

    /// <summary>
    /// Creates a new custom category specific to this account.
    /// </summary>
    /// <param name="name">The category name.</param>
    /// <param name="description">The category description.</param>
    /// <param name="type">The movement type for the category.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult CreateCustomCategory(Name name, Description description, MovementType type, Guid userId,
        LimitValue? customCategoryLimit = null, string? avatar = null, string? color = null,
        Andor.Accounts.Domain.Categories.ValueObjects.CategoryId? categoryId = null)
    {
        ValidateMember(userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.CustomCategoriesMax, customCategoryLimit, CustomCategoryCount);

        if (name?.Value is { Length: > 0 } nameValue && CategoryNameTaken(nameValue, type, null))
        {
            AddNotification(nameof(Name), AccountErrorMessages.CategoryNameAlreadyExists, AccountErrorCode.CategoryNameAlreadyExists);
        }

        ValidateVisuals(avatar, color);

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var (categoryResult, category) = Category.New(categoryId ?? Andor.Accounts.Domain.Categories.ValueObjects.CategoryId.New(),
            name!, description, type, Id, avatar, color);
        if (categoryResult.IsFailure)
        {
            return categoryResult;
        }

        var nextOrder = GetNextOrder(_categories, x => x.Order);
        _categories.Add(new AccountCategory(this, category!, nextOrder));
        RaiseDomainEvent(AccountCategoryAddedDomainEvent.FromAggregator(this, userId) with
        {
            AccountHistory = History(AccountEventKinds.Categories, "category_" + AccountEventActions.Created, userId,
                category!.Name.Value, refType: "category", refId: category.Id.Value),
        });

        return DomainResult.Success();
    }

    /// <summary>
    /// Adds a template subcategory to the account. The subcategory's category and 
    /// optional payment method must already belong to this account.
    /// </summary>
    /// <param name="subCategory">The template subcategory to add. Must be a template and not deleted.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult AddTemplateSubCategory(SubCategory subCategory, Guid userId)
    {
        ValidateMember(userId);

        if (subCategory == null)
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryCannotBeNull, AccountErrorCode.SubCategoryCannotBeNull);
        }

        if (subCategory != null && !subCategory.IsTemplate)
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryMustBeTemplate, AccountErrorCode.SubCategoryMustBeTemplate);
        }

        if (subCategory != null && _subCategories.Any(x => x.SubCategoryId == subCategory.Id))
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryAlreadyAdded, AccountErrorCode.SubCategoryAlreadyAdded);
        }

        if (subCategory != null)
        {
            ValidateCategoryBelongsToAccount(subCategory.CategoryId, nameof(SubCategory));
        }

        if (subCategory != null && subCategory.DefaultPaymentMethodId.HasValue)
        {
            ValidatePaymentMethodBelongsToAccount(
                subCategory.DefaultPaymentMethodId.Value,
                nameof(SubCategory),
                AccountErrorCode.SubCategoryPaymentMethodNotInAccount,
                AccountErrorMessages.SubCategoryPaymentMethodNotInAccount);
        }

        var result = Validate();

        if (result.IsSuccess)
        {
            var nextOrder = GetNextOrder(_subCategories, x => x.Order);
            _subCategories.Add(new AccountSubCategory(this, subCategory!, nextOrder));
            RaiseDomainEvent(AccountSubCategoryAddedDomainEvent.FromAggregator(this, userId));
        }

        return result;
    }

    /// <summary>
    /// Creates a new custom subcategory specific to this account. The category and 
    /// optional payment method must already belong to this account.
    /// </summary>
    /// <param name="name">The subcategory name.</param>
    /// <param name="description">The subcategory description.</param>
    /// <param name="category">The parent category. Must belong to this account.</param>
    /// <param name="defaultPaymentMethod">Optional default payment method. If provided, must belong to this account and match the category type.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    /// <summary>A new subcategory needs a category of the account, with room and without one of the same name.</summary>
    private void ValidatePlacement(Name name, Category? category)
    {
        if (category == null)
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryCannotBeNull, AccountErrorCode.CategoryCannotBeNull);
            return;
        }

        ValidateCategoryBelongsToAccount(category.Id, nameof(Category));

        // Same (effective) name in the same category (case-insensitive), deleted subcategories aside.
        var nameValue = name.Value;
        if (!string.IsNullOrEmpty(nameValue) && SubCategoryNameTaken(nameValue, category.Id, null))
        {
            AddNotification(nameof(Name), AccountErrorMessages.SubCategoryNameAlreadyExists, AccountErrorCode.SubCategoryNameAlreadyExists);
        }

        if (SubCategoryCount(category.Id) >= MaxSubCategoriesPerCategory)
        {
            AddNotification(nameof(Category), AccountErrorMessages.SubCategoryLimitReached, AccountErrorCode.SubCategoryLimitReached);
        }
    }

    public DomainResult CreateCustomSubCategory(
        Name name,
        Description description,
        Category? category,
        PaymentMethod? defaultPaymentMethod,
        Guid userId,
        SubCategoryId? subCategoryId = null)
    {
        ValidateMember(userId);

        ValidatePlacement(name, category);

        if (defaultPaymentMethod != null)
        {
            var link = _paymentMethods.FirstOrDefault(x => x.PaymentMethodId == defaultPaymentMethod.Id);
            if (link is null || !link.IsActive || defaultPaymentMethod.IsLocked)
            {
                AddNotification(nameof(PaymentMethod), AccountErrorMessages.SubCategoryPaymentMethodNotInAccount,
                    AccountErrorCode.SubCategoryPaymentMethodNotInAccount);
            }
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        // Validate() fails when the category is missing, so it is never null here.
        ArgumentNullException.ThrowIfNull(category);

        var (subCategoryResult, subCategory) = SubCategory.New(subCategoryId ?? SubCategoryId.New(), name, description ?? Description.Empty, category, Id);
        if (subCategoryResult.IsFailure)
        {
            return subCategoryResult;
        }

        if (defaultPaymentMethod != null)
        {
            var setPaymentMethodResult = subCategory!.SetDefaultPaymentMethod(defaultPaymentMethod);
            if (setPaymentMethodResult.IsFailure)
            {
                return setPaymentMethodResult;
            }
        }

        var nextOrder = GetNextOrder(_subCategories, x => x.Order);
        _subCategories.Add(new AccountSubCategory(this, subCategory!, nextOrder));
        RaiseDomainEvent(AccountSubCategoryAddedDomainEvent.FromAggregator(this, userId) with
        {
            AccountHistory = History(AccountEventKinds.Categories, "subcategory_" + AccountEventActions.Created, userId,
                subCategory!.Name.Value, refType: "subcategory", refId: subCategory.Id.Value),
        });

        return DomainResult.Success();
    }

    /// <summary>
    /// Adds a template payment method to the account. Template payment methods are predefined
    /// payment methods that can be shared across multiple accounts.
    /// </summary>
    /// <param name="paymentMethod">The template payment method to add. Must be a template and not deleted.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult AddTemplatePaymentMethod(PaymentMethod paymentMethod, Guid userId)
    {
        ValidateMember(userId);

        if (paymentMethod == null)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodCannotBeNull, AccountErrorCode.PaymentMethodCannotBeNull);
        }

        if (paymentMethod != null && !paymentMethod.IsTemplate)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodMustBeTemplate, AccountErrorCode.PaymentMethodMustBeTemplate);
        }

        if (paymentMethod != null && _paymentMethods.Any(x => x.PaymentMethodId == paymentMethod.Id))
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.PaymentMethodAlreadyAdded, AccountErrorCode.PaymentMethodAlreadyAdded);
        }

        if (paymentMethod != null && paymentMethod.IsDeleted)
        {
            AddNotification(nameof(PaymentMethod), AccountErrorMessages.CannotAddDeletedPaymentMethod, AccountErrorCode.CannotAddDeletedPaymentMethod);
        }

        var result = Validate();

        if (result.IsSuccess)
        {
            var nextOrder = GetNextOrder(_paymentMethods, x => x.Order);
            _paymentMethods.Add(new AccountPaymentMethod(this, paymentMethod!, nextOrder));
            RaiseDomainEvent(AccountPaymentMethodAddedDomainEvent.FromAggregator(this, userId));
        }

        return result;
    }

    /// <summary>
    /// Links (adds) a user as a member of this account with the specified permission level.
    /// Who may add members is decided by the role permission matrix.
    /// </summary>
    /// <param name="user">The user to add as a member. Cannot be null or already a member.</param>
    /// <param name="permissionType">The permission level to grant to the new member (Viewer, Editor, or Owner).</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; only an Owner grants or removes the Owner role.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult LinkMember(User user, PermissionType permissionType, Guid userId, LimitValue? memberLimit = null)
    {
        ValidateMember(userId);
        ValidateOwnerGrant(permissionType, userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MembersMax, memberLimit, MemberSeatCount);

        if (user == null)
        {
            AddNotification(nameof(User), AccountErrorMessages.UserCannotBeNull, AccountErrorCode.UserCannotBeNull);
        }

        if (user != null && _members.Any(x => x.UserId.Equals(user.Id)))
        {
            AddNotification(nameof(User), AccountErrorMessages.UserAlreadyMember, AccountErrorCode.UserAlreadyMember);
        }

        var result = Validate();

        if (result.IsSuccess)
        {
            AddMemberRecord(user!, permissionType);
            RaiseDomainEvent(AccountMemberAddedDomainEvent.FromAggregator(this, userId) with
            {
                AccountHistory = userId != user!.Id.Value
                    ? History(AccountEventKinds.Members, AccountEventActions.Added, userId, meta: RoleName(permissionType),
                        refType: "user", refId: user.Id.Value)
                    : null,
            });
        }

        return result;
    }

    /// <summary>
    /// Adds the member record. Shared by <see cref="LinkMember"/> and the invite acceptance paths, which raise their own
    /// event.
    /// </summary>
    private void AddMemberRecord(User user, PermissionType permissionType)
        => _members.Add(new AccountUser(this, user, permissionType, GetNextOrder(_members, x => x.Order)));

    /// <summary>
    /// Removes a member from this account. Who may remove members is decided by the role permission matrix.
    /// Cannot remove the last Owner from the account.
    /// </summary>
    /// <param name="user">The user to remove from the account members. Cannot be null.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; only an Owner grants or removes the Owner role.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult RemoveMember(User user, Guid userId)
    {
        ValidateMember(userId);

        if (user == null)
        {
            AddNotification(nameof(User), AccountErrorMessages.UserCannotBeNull, AccountErrorCode.UserCannotBeNull);
        }

        var memberToRemove = user != null ? _members.FirstOrDefault(x => x.UserId.Equals(user.Id)) : null;
        if (memberToRemove == null)
        {
            AddNotification(nameof(User), AccountErrorMessages.UserNotMember, AccountErrorCode.UserNotMember);
        }

        if (memberToRemove is not null && memberToRemove.UserId == BillingOwnerUserId)
        {
            // ADR-0010: the account runs on this person's plan
            AddNotification(nameof(User), AccountErrorMessages.BillingOwnerCannotLeave, AccountErrorCode.BillingOwnerCannotLeave);
        }

        // Validate: only an Owner removes an Owner, and never the last one
        if (memberToRemove?.PermissionType == PermissionType.Owner)
        {
            ValidateOwnerGrant(PermissionType.Owner, userId);

            var ownerCount = _members.Count(x => x.PermissionType == PermissionType.Owner);
            if (ownerCount <= 1)
            {
                AddNotification(nameof(User), AccountErrorMessages.AccountShouldHaveOneOwner, AccountErrorCode.AccountShouldHaveOneOwner);
            }
        }

        var result = Validate();

        if (result.IsSuccess)
        {
            _ = _members.Remove(memberToRemove!);
            RaiseDomainEvent(AccountMemberRemovedDomainEvent.FromAggregator(this, userId) with
            {
                AccountHistory = History(AccountEventKinds.Members,
                    memberToRemove!.UserId == userId ? AccountEventActions.Left : AccountEventActions.Removed, userId,
                    refType: "user", refId: memberToRemove.UserId),
            });
        }

        return result;
    }

    /// <summary>
    /// Invites an existing system user to become a member of this account.
    /// Who may invite is decided by the role permission matrix.
    /// </summary>
    /// <param name="invitedUserId">The ID of the existing user to invite. Cannot already be a member or have an active invite.</param>
    /// <param name="permissionType">The permission level to grant when the invite is accepted.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; only an Owner grants or removes the Owner role.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult InviteMemberByUser(UserId invitedUserId, PermissionType permissionType, Guid userId,
        LimitValue? memberLimit = null, InviteNotice? notice = null, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        ValidateMember(userId);
        ValidateOwnerGrant(permissionType, userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MembersMax, memberLimit, MemberSeatCountAt(now));

        if (invitedUserId == default)
        {
            AddNotification(nameof(UserId), AccountErrorMessages.InviteCannotBeNull, AccountErrorCode.InviteCannotBeNull);
        }

        if (invitedUserId != default && _members.Any(x => x.UserId == invitedUserId.Value))
        {
            AddNotification(nameof(UserId), AccountErrorMessages.CannotInviteExistingMember, AccountErrorCode.CannotInviteExistingMember);
        }

        if (invitedUserId != default && _invites.Any(x => SameInvitee(x, invitedUserId, null) && x.IsPending(now)))
        {
            AddNotification(nameof(UserId), AccountErrorMessages.InviteAlreadyExists, AccountErrorCode.InviteAlreadyExists);
        }

        var result = Validate();

        if (result.IsFailure)
        {
            return result;
        }

        var (inviteResult, invite) = Invite.NewForUser(Id, invitedUserId, permissionType, now);

        if (inviteResult.IsFailure)
        {
            return inviteResult;
        }

        RetireExpiredInvites(invitedUserId, null, now);
        var token = invite!.IssueToken(now);
        _invites.Add(invite);
        RaiseDomainEvent(AccountMemberInvitedDomainEvent.FromAggregator(this, userId) with
        {
            AccountHistory = History(AccountEventKinds.Members, AccountEventActions.Invited, userId, InviteSubject(invite),
                meta: RoleName(permissionType), refType: "user", refId: invitedUserId.Value),
        });
        RaiseInviteNotice(invite, notice, token);

        return DomainResult.Success();
    }

    /// <summary>
    /// Invites a person by email to become a member of this account. This is used when the person
    /// doesn't have a system account yet. The invite will be linked to their user ID when they create an account.
    /// Who may invite is decided by the role permission matrix.
    /// </summary>
    /// <param name="email">The email address of the person to invite. Cannot have an active invite already.</param>
    /// <param name="permissionType">The permission level to grant when the invite is accepted.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; only an Owner grants or removes the Owner role.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult InviteMemberByEmail(Email email, PermissionType permissionType, Guid userId,
        LimitValue? memberLimit = null, InviteNotice? notice = null, string? inviterEmail = null, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        ValidateMember(userId);
        ValidateOwnerGrant(permissionType, userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MembersMax, memberLimit, MemberSeatCountAt(now));

        if (email == null)
        {
            AddNotification(nameof(Email), AccountErrorMessages.InviteCannotBeNull, AccountErrorCode.InviteCannotBeNull);
        }

        // The inviter is a member already: inviting the own login e-mail would add nobody. (Other members' e-mails are
        // not known here; such an invite can never be accepted, since the invitee is a member.)
        if (email != null && !string.IsNullOrWhiteSpace(inviterEmail)
            && email.Value.Equals(inviterEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            AddNotification(nameof(Email), AccountErrorMessages.CannotInviteExistingMember, AccountErrorCode.CannotInviteExistingMember);
        }

        // An expired invite no longer holds the address: inviting it again replaces the expired one.
        if (email != null && _invites.Any(x => SameInvitee(x, null, email) && x.IsPending(now)))
        {
            AddNotification(nameof(Email), AccountErrorMessages.InviteAlreadyExists, AccountErrorCode.InviteAlreadyExists);
        }

        var result = Validate();

        if (result.IsFailure)
        {
            return result;
        }

        var (inviteResult, invite) = Invite.NewForEmail(Id, email!, permissionType, now);

        if (inviteResult.IsFailure)
        {
            return inviteResult;
        }

        RetireExpiredInvites(null, email, now);
        var token = invite!.IssueToken(now);
        _invites.Add(invite);
        RaiseDomainEvent(AccountMemberInvitedDomainEvent.FromAggregator(this, userId) with
        {
            AccountHistory = History(AccountEventKinds.Members, AccountEventActions.Invited, userId, email!.Value,
                meta: RoleName(permissionType), refType: "invite", refId: invite.Id.Value),
        });
        RaiseInviteNotice(invite, notice, token);

        return DomainResult.Success();
    }

    /// <summary>
    /// Accepts an invite to join this account. The user must have an active invite and
    /// the invite must be linked to their user ID. On success, the invited user is
    /// synchronously added as a member with the invite's permission (see <see cref="AddMemberRecord"/>)
    /// and the invite-accepted domain event is raised.
    /// </summary>
    /// <param name="inviteId">The ID of the invite to accept.</param>
    /// <param name="userId">The ID of the user accepting the invite. Must match the invite's user ID.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult RespondInvite(InviteId inviteId, Guid userId, string? userEmail = null, DateTime? utcNow = null)
    {
        var invite = _invites.FirstOrDefault(x => x.Id == inviteId);

        if (invite == null)
        {
            AddNotification(nameof(Invite), AccountErrorMessages.InviteNotFound, AccountErrorCode.InviteNotFound);
            return Validate();
        }

        // Checked before the invite is claimed, so an expired invite is never linked to the caller.
        if (invite.IsOpen && invite.IsExpired(utcNow ?? DateTime.UtcNow))
        {
            AddNotification(nameof(Invite), AccountErrorMessages.InviteExpired, AccountErrorCode.InviteExpired);
            return Validate();
        }

        if (!ClaimInvite(invite, userId, userEmail))
        {
            AddNotification(nameof(userId), AccountErrorMessages.UserNotInvited, AccountErrorCode.UserNotInvited);
            return Validate();
        }

        // Guard before mutating the invite: if the invitee is already a member (e.g. the invite
        // is answered twice), fail here rather than marking the invite Accepted without actually
        // adding a member.
        if (_members.Any(x => x.UserId.Equals(userId)))
        {
            AddNotification(nameof(User), AccountErrorMessages.UserAlreadyMember, AccountErrorCode.UserAlreadyMember);
            return Validate();
        }

        var result = invite.Accept();

        if (result.IsSuccess)
        {
            AddMemberRecord(new User { Id = invite.UserId!.Value }, invite.Permission);
            RaiseDomainEvent(AccountMemberInviteAcceptedDomainEvent.FromAggregator(this, inviteId.Value, userId, userId) with
            {
                AccountHistory = History(AccountEventKinds.Members, AccountEventActions.InviteAccepted, userId,
                    meta: RoleName(invite.Permission), refType: "user", refId: userId),
            });
        }

        return result;
    }

    /// <summary>
    /// Rejects an invite to join this account. The user must have an active invite and
    /// the invite must be linked to their user ID.
    /// </summary>
    /// <param name="inviteId">The ID of the invite to reject.</param>
    /// <param name="userId">The ID of the user rejecting the invite. Must match the invite's user ID.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult RejectInvite(InviteId inviteId, Guid userId, string? userEmail = null)
    {
        var invite = _invites.FirstOrDefault(x => x.Id == inviteId);

        if (invite == null)
        {
            AddNotification(nameof(Invite), AccountErrorMessages.InviteNotFound, AccountErrorCode.InviteNotFound);
            return Validate();
        }

        if (!ClaimInvite(invite, userId, userEmail))
        {
            AddNotification(nameof(userId), AccountErrorMessages.UserNotInvited, AccountErrorCode.UserNotInvited);
            return Validate();
        }

        var result = invite.Reject();

        if (result.IsSuccess)
        {
            RaiseDomainEvent(AccountMemberInviteDeclinedDomainEvent.FromAggregator(this, inviteId.Value, userId, userId) with
            {
                AccountHistory = History(AccountEventKinds.Members, AccountEventActions.InviteDeclined, userId, refType: "user",
                    refId: userId),
            });
        }

        return result;
    }

    /// <summary>
    /// Adds a financial movement to this account. The movement's subcategory, payment method,
    /// and category must all belong to this account. A payment method works for income and expenses.
    /// </summary>
    /// <param name="movement">The financial movement to add. Cannot be null.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult AddFinancialMovement(FinancialMovement movement, Guid userId,
        LimitValue? monthlyTransactionLimit = null, long transactionsInMovementMonth = 0)
    {
        ValidateMember(userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MonthlyTransactionsMax, monthlyTransactionLimit, transactionsInMovementMonth);

        if (movement == null)
        {
            AddNotification(nameof(FinancialMovement),
                FinancialMovementErrorMessages.FinancialMovementCannotBeNull,
                FinancialMovementErrorCode.FinancialMovementCannotBeNull);
        }

        if (movement != null)
        {
            ValidateMovementParts(movement, previousPaymentMethodId: null);
        }

        var result = Validate();

        if (result.IsSuccess)
        {
            RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, movement!, userId));
            LastUpdate = DateTime.UtcNow;
        }

        return result;
    }

    /// <summary>
    /// Removes a financial movement from this account.
    /// </summary>
    /// <param name="movement">The financial movement to remove. Cannot be null.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult RemoveFinancialMovement(FinancialMovement movement, Guid userId)
    {
        ValidateMember(userId);

        if (movement is { IsExtraPayment: true })
        {
            AddNotification(nameof(FinancialMovement), FinancialMovementErrorMessages.SplitPaymentIsFixed, FinancialMovementErrorCode.SplitPaymentIsFixed);
        }

        if (movement == null)
        {
            AddNotification(nameof(FinancialMovement), AccountErrorMessages.FinancialMovementCannotBeNull, AccountErrorCode.FinancialMovementCannotBeNull);
        }

        var result = Validate();

        if (result.IsSuccess)
        {
            if (!movement!.IsDeleted)
            {
                _ = movement.Delete(userId, DateTime.UtcNow);
            }

            RaiseDomainEvent(AccountFinancialMovementRemovedDomainEvent.FromAggregator(this, movement, userId));
            LastUpdate = DateTime.UtcNow;
        }

        return result;
    }

    /// <summary>
    /// Edits a financial movement's fields in place, keeping its identity. Only valid when the
    /// edit keeps the movement in the same month and the same movement type — callers must route
    /// month/type changes through <see cref="RemoveFinancialMovement"/> + <see cref="AddFinancialMovement"/>
    /// instead, so the CashFlow projection can move the value across monthly/type buckets.
    /// </summary>
    /// <param name="movement">The financial movement, already updated with its new values.</param>
    /// <param name="previousValue">The movement's value before the edit, used to update the CashFlow projection.</param>
    /// <param name="previousStatus">The movement's status before the edit, used to update the CashFlow projection.</param>
    /// <param name="userId">The ID of the user performing the action. Must be a member; the role permission matrix (ADR-0010) decides the rest.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult EditFinancialMovement(
        FinancialMovement movement,
        decimal previousValue,
        MovementStatus previousStatus,
        Guid userId,
        Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId? previousPaymentMethodId = null)
    {
        ValidateMember(userId);

        if (movement == null)
        {
            AddNotification(nameof(FinancialMovement),
                FinancialMovementErrorMessages.FinancialMovementCannotBeNull,
                FinancialMovementErrorCode.FinancialMovementCannotBeNull);
        }

        if (movement != null)
        {
            ValidateMovementParts(movement, previousPaymentMethodId ?? movement.PaymentMethodId);
        }

        var result = Validate();

        if (result.IsSuccess)
        {
            RaiseDomainEvent(AccountFinancialMovementEditedDomainEvent.FromAggregator(
                this, movement!, previousValue, previousStatus, userId));
            LastUpdate = DateTime.UtcNow;
        }

        return result;
    }

    /// <summary>
    /// Soft deletes this account by marking it as deleted. The account data is preserved
    /// but will not be accessible in normal operations.
    /// Who may delete is decided by the role permission matrix.
    /// </summary>
    /// <param name="userId">The ID of the user performing the deletion. Must be a member; only an Owner grants or removes the Owner role.</param>
    /// <returns>A domain result indicating success or failure with validation errors.</returns>
    public DomainResult SoftDelete(Guid userId)
    {
        ValidateMember(userId);

        var result = Validate();

        if (result.IsSuccess)
        {
            IsDeleted = true;
            RaiseDomainEvent(AccountDeletedDomainEvent.FromAggregator(this, userId));
        }

        return result;
    }

    /// <summary>Members plus pending invites: an invite takes a seat as soon as it is sent, until it expires.</summary>
    public int MemberSeatCount => MemberSeatCountAt(DateTime.UtcNow);

    /// <summary><see cref="MemberSeatCount"/> at a given time: expired invites free their seat.</summary>
    public int MemberSeatCountAt(DateTime utcNow) => _members.Count + _invites.Count(i => i.IsPending(utcNow));

    /// <summary>Categories created for this account (templates do not count).</summary>
    public int CustomCategoryCount => _categories.Count(c => c.Category is { IsTemplate: false, IsDeleted: false });

    #region Private Validation Methods

    /// <summary>
    /// Plan limit of the budget's billing owner (ADR-0010). Only blocks creating one more resource: being above a limit
    /// after a downgrade is valid and nothing is removed. No limit given means the caller does not enforce one.
    /// </summary>
    private void EnsureWithinPlanLimit(string key, LimitValue? limit, long current)
    {
        if (limit is not null && !limit.AllowsOneMore(current))
        {
            AddNotification(key,
                $"The plan allows {limit.Max} for '{key}' and {current} are in use. Upgrade the plan to add more.",
                AccountErrorCode.PlanLimitReached);
        }
    }

    /// <summary>
    /// Validates that the acting user is a member of the account. What each role may do is decided by the configurable
    /// role → permission matrix before the command reaches the aggregate (ADR-0010); the aggregate keeps the invariants.
    /// </summary>
    private void ValidateMember(Guid userId)
    {
        if (_members.All(x => x.UserId != userId))
        {
            AddNotification(nameof(userId), AccountErrorMessages.UserNotMember, AccountErrorCode.UserNotMember);
        }
    }

    /// <summary>Invariant: only an Owner can make someone an Owner (or remove an Owner).</summary>
    private void ValidateOwnerGrant(PermissionType permissionType, Guid userId)
    {
        if (permissionType != PermissionType.Owner)
        {
            return;
        }

        var member = _members.FirstOrDefault(x => x.UserId == userId);
        if (member is not null && member.PermissionType != PermissionType.Owner)
        {
            AddNotification(nameof(userId), AccountErrorMessages.OnlyOwnerCanInviteMembers, AccountErrorCode.OnlyOwnerCanInviteMembers);
        }
    }

    /// <summary>
    /// Validates if the category belongs to this account.
    /// </summary>
    private void ValidateCategoryBelongsToAccount(Andor.Accounts.Domain.Categories.ValueObjects.CategoryId categoryId, string propertyName)
    {
        if (_categories.Any(x => x.CategoryId == categoryId))
            return;

        // Use specific error code based on context
        if (propertyName == nameof(FinancialMovement))
        {
            AddNotification(propertyName,
                FinancialMovementErrorMessages.CategoryNotInAccount,
                FinancialMovementErrorCode.CategoryNotInAccount);
        }
        else
        {
            AddNotification(propertyName,
                AccountErrorMessages.SubCategoryCategoryNotInAccount,
                AccountErrorCode.SubCategoryCategoryNotInAccount);
        }
    }

    /// <summary>
    /// Validates if the subcategory belongs to this account.
    /// </summary>
    private void ValidateSubCategoryBelongsToAccount(Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId subCategoryId, string propertyName)
    {
        if (_subCategories.Any(x => x.SubCategoryId == subCategoryId))
            return;

        // Use specific error code based on context
        if (propertyName == nameof(FinancialMovement))
        {
            AddNotification(propertyName,
                FinancialMovementErrorMessages.SubCategoryNotInAccount,
                FinancialMovementErrorCode.SubCategoryNotInAccount);
        }
        else
        {
            AddNotification(propertyName,
                AccountErrorMessages.FinancialMovementSubCategoryNotInAccount,
                AccountErrorCode.FinancialMovementSubCategoryNotInAccount);
        }
    }

    /// <summary>
    /// The subcategory or every line, the payment method and the invoice card belong to the account; the payment method
    /// is active, unless it is the one the movement already had (editing an old movement keeps it).
    /// </summary>
    private void ValidateMovementParts(FinancialMovement movement,
        Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId? previousPaymentMethodId,
        IReadOnlySet<Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId>? previousSubCategoryIds = null)
    {
        ValidateMovementPeriods(movement, previousPaymentMethodId, previousSubCategoryIds);

        if (movement.SubCategoryId is { } subCategoryId)
        {
            ValidateSubCategoryBelongsToAccount(subCategoryId, nameof(FinancialMovement));
        }

        foreach (var line in movement.Lines)
        {
            ValidateSubCategoryBelongsToAccount(line.SubCategoryId, nameof(FinancialMovement));
        }

        if (movement.SubCategory != null)
        {
            ValidateCategoryBelongsToAccount(movement.SubCategory.CategoryId, nameof(FinancialMovement));
        }

        ValidatePaymentMethodBelongsToAccount(
            movement.PaymentMethodId,
            nameof(FinancialMovement),
            FinancialMovementErrorCode.PaymentMethodNotInAccount,
            FinancialMovementErrorMessages.PaymentMethodNotInAccount);

        var link = _paymentMethods.FirstOrDefault(x => x.PaymentMethodId == movement.PaymentMethodId);
        if (link is { IsActive: false } && previousPaymentMethodId != movement.PaymentMethodId)
        {
            AddNotification(nameof(FinancialMovement.PaymentMethod), FinancialMovementErrorMessages.PaymentMethodInactive,
                FinancialMovementErrorCode.PaymentMethodInactive);
        }

        if (movement.InvoiceCardId is { } card)
        {
            ValidatePaymentMethodBelongsToAccount(card, nameof(FinancialMovement.InvoiceCardId),
                FinancialMovementErrorCode.PaymentMethodNotInAccount, FinancialMovementErrorMessages.PaymentMethodNotInAccount);
        }
    }

    /// <summary>
    /// Validates if the payment method belongs to this account.
    /// </summary>
    private void ValidatePaymentMethodBelongsToAccount(Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId paymentMethodId, string propertyName, Andor.Domain.Common.ValuesObjects.DomainErrorCode errorCode, string errorMessage)
    {
        if (_paymentMethods.All(x => x.PaymentMethodId != paymentMethodId))
        {
            AddNotification(propertyName, errorMessage, errorCode);
        }
    }

    /// <summary>
    /// Calculates the next Order value for a collection.
    /// </summary>
    private static int GetNextOrder<T>(IEnumerable<T> collection, Func<T, int> orderSelector)
    {
        return collection.Any()
            ? collection.Max(orderSelector) + 1
            : 1;
    }

    #endregion
}
