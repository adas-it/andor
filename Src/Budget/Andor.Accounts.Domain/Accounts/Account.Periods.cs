using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

public partial class Account
{
    public DomainResult SetCategoryPeriod(CategoryId id, DateOnly? from, DateOnly? to, Guid userId)
    {
        ValidateMember(userId);
        var link = ActiveCategory(id);
        if (link is null)
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryNotFound, AccountErrorCode.CategoryNotFound);
            return Validate();
        }

        var result = ValidatePeriod(from, to);
        if (result.IsFailure)
        {
            return result;
        }

        (link.ValidFrom, link.ValidTo) = (FirstOfMonth(from), FirstOfMonth(to));
        _modifiedCategories.Add(id.Value);
        Changed(nameof(Category), id.Value, "updated", userId);
        return result;
    }

    public DomainResult SetSubCategoryPeriod(SubCategoryId id, DateOnly? from, DateOnly? to, Guid userId)
    {
        ValidateMember(userId);
        var link = ActiveSubCategory(id);
        if (link is null)
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryNotFound, AccountErrorCode.SubCategoryNotFound);
            return Validate();
        }

        var result = ValidatePeriod(from, to);
        if (result.IsFailure)
        {
            return result;
        }

        (link.ValidFrom, link.ValidTo) = (FirstOfMonth(from), FirstOfMonth(to));
        _modifiedSubCategories.Add(id.Value);
        Changed(nameof(SubCategory), id.Value, "updated", userId);
        return result;
    }

    public DomainResult SetPaymentMethodPeriod(PaymentMethodId id, DateOnly? from, DateOnly? to, Guid userId)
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

        var result = ValidatePeriod(from, to);
        if (result.IsFailure)
        {
            return result;
        }

        (link.ValidFrom, link.ValidTo) = (FirstOfMonth(from), FirstOfMonth(to));
        _modifiedPaymentMethods.Add(id.Value);
        Changed(nameof(PaymentMethod), id.Value, "updated", userId);
        return result;
    }

    private static DateOnly? FirstOfMonth(DateOnly? date) => date is { } d ? ValidityPeriod.MonthOf(d) : null;

    private DomainResult ValidatePeriod(DateOnly? from, DateOnly? to)
    {
        if (FirstOfMonth(from) > FirstOfMonth(to))
        {
            AddNotification(nameof(AccountCategory.ValidTo), AccountErrorMessages.InvalidPeriod, AccountErrorCode.InvalidPeriod);
        }

        return Validate();
    }

    /// <summary>Whether the method can be picked for a movement of this date.</summary>
    private bool PaymentMethodCovers(PaymentMethodId id, DateTime date)
        => _paymentMethods.FirstOrDefault(x => x.PaymentMethodId == id) is not { } link ||
           ValidityPeriod.Covers(link.ValidFrom, link.ValidTo, date);

    private bool SubCategoryCovers(SubCategoryId id, DateTime date)
    {
        if (_subCategories.FirstOrDefault(x => x.SubCategoryId == id) is not { } link)
        {
            return true;
        }

        var category = _categories.FirstOrDefault(x => x.CategoryId == link.SubCategory?.CategoryId);
        return ValidityPeriod.Covers(link.ValidFrom, link.ValidTo, date) &&
               (category is null || ValidityPeriod.Covers(category.ValidFrom, category.ValidTo, date));
    }

    /// <summary>
    /// What is newly chosen must be in use in the month of the movement; what the movement already had is kept. The
    /// later installments of a purchase follow the first one, which carries the date of the purchase.
    /// </summary>
    private void ValidateMovementPeriods(FinancialMovement movement, PaymentMethodId? previousPaymentMethodId,
        IReadOnlySet<SubCategoryId>? previousSubCategoryIds)
    {
        if (movement.Installment is { Number: > 1 })
        {
            return;
        }

        var outside = previousPaymentMethodId != movement.PaymentMethodId && !PaymentMethodCovers(movement.PaymentMethodId, movement.Date);
        // an edit that does not say what the movement had before keeps its subcategories
        if (previousPaymentMethodId is null || previousSubCategoryIds is not null)
        {
            var chosen = movement.Lines.Select(x => x.SubCategoryId).ToList();
            if (movement.SubCategoryId is { } single)
            {
                chosen.Add(single);
            }

            outside |= chosen.Any(x => previousSubCategoryIds?.Contains(x) != true && !SubCategoryCovers(x, movement.Date));
        }

        if (outside)
        {
            AddNotification(nameof(FinancialMovement.Date), FinancialMovementErrorMessages.OutsidePeriod,
                FinancialMovementErrorCode.OutsidePeriod);
        }
    }
}
