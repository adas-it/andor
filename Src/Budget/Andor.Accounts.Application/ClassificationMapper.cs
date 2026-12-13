using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Application;

/// <summary>
/// Category / subcategory / payment method outputs with the <b>effective</b> values of the account: a template's
/// overrides (name, icon, color, suggestion, active) live on the link.
/// </summary>
internal static class ClassificationMapper
{
    public static IEnumerable<AccountCategory> ActiveCategories(this Account account)
        => account.Categories.Where(x => x.Category is { IsDeleted: false });

    public static IEnumerable<AccountSubCategory> ActiveSubCategories(this Account account)
        => account.SubCategories.Where(x => x.SubCategory is { IsDeleted: false });

    public static IEnumerable<AccountPaymentMethod> ActivePaymentMethodLinks(this Account account)
        => account.PaymentMethods.Where(x => x.PaymentMethod is { IsDeleted: false });

    private static string? MonthText(DateOnly? month) => month?.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    public static CategoryOutput ToCategoryOutput(this AccountCategory link, Account account)
    {
        var category = link.Category!;
        return new CategoryOutput
        {
            Id = category.Id.ToString(),
            Name = link.EffectiveName,
            Description = category.Description?.Value ?? string.Empty,
            Type = new CategoryTypeOutput(category.Type.Key, category.Type.Name),
            Order = link.Order,
            IsTemplate = category.IsTemplate,
            IsActive = link.IsActive,
            ValidFrom = MonthText(link.ValidFrom),
            ValidTo = MonthText(link.ValidTo),
            Avatar = link.EffectiveAvatar,
            Color = link.EffectiveColor,
            SubCategoryCount = account.ActiveSubCategories().Count(x => x.RequiredSubCategory.CategoryId == category.Id),
        };
    }

    public static SubCategoryOutput ToSubCategoryOutput(this AccountSubCategory link, Account account,
        IReadOnlyDictionary<Guid, MemberProfile>? members = null)
    {
        var sub = link.RequiredSubCategory;
        var categoryLink = account.Categories.FirstOrDefault(x => x.CategoryId == sub.CategoryId);
        var suggestionId = link.EffectiveDefaultPaymentMethodId;
        var suggestion = suggestionId is { } id
            ? account.ActivePaymentMethodLinks().FirstOrDefault(x => x.PaymentMethodId == id)
            : null;

        return new SubCategoryOutput
        {
            Id = sub.Id.ToString(),
            Name = link.EffectiveName,
            Description = sub.Description?.Value ?? string.Empty,
            Category = categoryLink is { Category: not null } ? categoryLink.ToCategoryOutput(account) : sub.RequiredCategory.ToCategoryOutput(null)!,
            DefaultPaymentMethod = suggestion?.ToPaymentMethodOutput(account, members),
            Order = link.Order,
            IsTemplate = sub.IsTemplate,
            IsActive = link.IsActive,
            ValidFrom = MonthText(link.ValidFrom),
            ValidTo = MonthText(link.ValidTo),
        };
    }

    public static PaymentMethodOutput ToPaymentMethodOutput(this AccountPaymentMethod link, Account account,
        IReadOnlyDictionary<Guid, MemberProfile>? members = null, int usageCount = 0, OpenInvoiceOutput? openInvoice = null)
    {
        var pm = link.RequiredPaymentMethod;
        PaymentMethodHolderOutput? holder = null;
        if (pm.HolderUserId is { } holderId)
        {
            var profile = members?.GetValueOrDefault(holderId);
            var name = profile?.Name ?? MemberProfile.Unknown;
            holder = new PaymentMethodHolderOutput(holderId.ToString(), name, profile?.Initials ?? MemberProfile.InitialsOf(name));
        }

        return new PaymentMethodOutput
        {
            Id = pm.Id.ToString(),
            Name = link.EffectiveName,
            Description = pm.Description?.Value ?? string.Empty,
            Order = link.Order,
            IsTemplate = pm.IsTemplate,
            Kind = (int)pm.Kind,
            ClosingDay = pm.ClosingDay,
            Last4 = pm.Last4,
            DueDay = pm.DueDay,
            Limit = pm.Limit,
            Holder = holder,
            Color = pm.Color,
            IsActive = link.IsActive,
            ValidFrom = MonthText(link.ValidFrom),
            ValidTo = MonthText(link.ValidTo),
            IsLocked = pm.IsLocked,
            IsAvailable = pm.Kind.IsAvailableFor(account.Country),
            UsageCount = usageCount,
            OpenInvoice = openInvoice,
        };
    }
}
