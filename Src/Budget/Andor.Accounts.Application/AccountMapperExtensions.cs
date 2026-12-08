using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovementStatuses;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Contracts.MovementTypes;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.SubCategories;

namespace Andor.Accounts.Application;

internal static class AccountMapperExtensions
{
    public static AccountOutput? ToAccountOutput(this Account? entity, Guid? currentUserId = null)
    {
        if (entity == null)
            return null;

        return new AccountOutput()
        {
            Id = entity.Id.ToString(),
            Name = entity.Name.Value ?? string.Empty,
            Description = entity.Description?.Value,
            Deleted = entity.IsDeleted,
            Country = entity.Country,
            Currency = new CurrencyOutput(entity.Currency.Id.ToString(), entity.Currency.Name.Value ?? string.Empty, entity.Currency.Iso, entity.Currency.Symbol),
            Participants = entity.Members
                .Select(m => new ParticipantOutput()
                {
                    Id = m.UserId.ToString(),
                    PermissionType = new PermissionTypeOutput(m.PermissionType.Key, m.PermissionType.Name)

                })
                .ToList(),
            OpeningBalance = entity.OpeningBalance,
            StartMonth = entity is { StartYear: { } year, StartMonth: { } month }
                ? new AccountStartMonthOutput(year.Value, month.Value)
                : null,
            MemberCount = entity.Members.Count,
            PendingInvites = entity.Invites.Count(i => i.IsPending(DateTime.UtcNow)),
            MyRole = currentUserId is { } me ? entity.Members.FirstOrDefault(m => m.UserId == me)?.PermissionType.Key ?? 0 : 0,
            IsBillingOwner = currentUserId is { } owner && entity.BillingOwnerUserId == owner,
            BillingOwnerUserId = entity.BillingOwnerUserId.ToString(),
        };
    }

    public static SubCategoryOutput? ToSubCategoryOutput(this SubCategory? entity, int order)
    {
        if (entity == null)
            return null;

        return new SubCategoryOutput()
        {
            Id = entity.Id.ToString(),
            Name = entity.Name.Value ?? string.Empty,
            Description = entity.Description?.Value,
            Category = entity.RequiredCategory.ToCategoryOutput(null) ?? throw new InvalidOperationException("The subcategory has no category loaded."),
            DefaultPaymentMethod = entity.DefaultPaymentMethod?.ToPaymentMethodOutput(null),
            Order = order,
            IsTemplate = entity.IsTemplate,
        };
    }

    public static CategoryOutput? ToCategoryOutput(this Category? entity, int? order)
    {
        if (entity == null)
            return null;

        return new CategoryOutput()
        {
            Id = entity.Id.ToString(),
            Name = entity.Name.Value ?? string.Empty,
            Description = entity.Description?.Value,
            Type = new CategoryTypeOutput(entity.Type.Key, entity.Type.Name),
            Order = order,
            IsTemplate = entity.IsTemplate,
        };
    }

    public static PaymentMethodOutput? ToPaymentMethodOutput(this PaymentMethod? entity, int? order)
    {
        if (entity == null)
            return null;

        return new PaymentMethodOutput()
        {
            Id = entity.Id.ToString(),
            Name = entity.Name.Value ?? string.Empty,
            Description = entity.Description?.Value,
            Order = order,
            IsTemplate = entity.IsTemplate,
        };
    }

    public static InviteOutput? ToInviteOutput(this Invite? entity, DateTime? utcNow = null)
    {
        if (entity == null)
            return null;

        return new InviteOutput()
        {
            Status = entity.StatusAt(utcNow ?? DateTime.UtcNow),
            CreatedAt = entity.CreatedAt,
            ExpiresAt = entity.ExpiresAt,
            Id = entity.Id.ToString(),
            AccountId = entity.AccountId.ToString(),
            Email = entity.Email?.Value,
            UserId = entity.UserId?.ToString(),
            PermissionKey = entity.Permission.Key,
            PermissionName = entity.Permission.Name,
            IsActive = entity.IsActive,
            IsAccepted = entity.IsAccepted,
        };
    }

    public static FinancialMovementOutput? ToFinancialMovementOutput(this FinancialMovement? entity)
    {
        if (entity == null)
            return null;

        return new FinancialMovementOutput()
        {
            Id = entity.Id.Value,
            Date = entity.Date,
            Description = entity.Description,
            Value = entity.Value,
            SubCategory = entity.SubCategory.ToSubCategoryOutput(0)!,
            Type = new MovementTypeOutput(entity.Type.Key, entity.Type.Name),
            Status = new FinancialMovementStatusOutput(entity.Status.Key, entity.Status.Name),
            PaymentMethod = entity.PaymentMethod.ToPaymentMethodOutput(null)!,
        };
    }
}
