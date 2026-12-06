using Andor.Foundation.Domain.Events;

namespace Andor.Users.Domain.Users.DomainEvents;

public record UserCreatedDomainEvent : DomainEvent
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public Guid PreferredCurrencyId { get; set; }
    public Guid PreferredLanguageId { get; set; }
    public bool MarketingOptIn { get; set; }
    public bool TermsAndConditionsAccepted { get; set; }
    public bool PrivacyPolicyAccepted { get; set; }

    public static UserCreatedDomainEvent FromAggregateRoot(User entity)
        => new UserCreatedDomainEvent() with
        {
            EventName = nameof(UserCreatedDomainEvent),
            Id = entity.Id,
            UserId = entity.Id,
            FirstName = entity.FirstName.Value ?? string.Empty,
            LastName = entity.LastName.Value ?? string.Empty,
            Email = entity.Email.Value,
            PreferredCurrencyId = entity.PreferredCurrencyId,
            PreferredLanguageId = entity.PreferredLanguageId,
            MarketingOptIn = entity.MarketingOptIn,
            TermsAndConditionsAccepted = entity.TermsAndConditionsAccepted,
            PrivacyPolicyAccepted = entity.PrivacyPolicyAccepted
        };
}

/// <summary>
/// The user changed their profile. Same fields as <see cref="UserCreatedDomainEvent"/>, so the consumers that keep a
/// copy of the user (Communications' Recipient, Accounts' MemberProfile) upsert it the same way.
/// </summary>
public record UserUpdatedDomainEvent : DomainEvent
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public Guid PreferredCurrencyId { get; set; }
    public Guid PreferredLanguageId { get; set; }
    public bool MarketingOptIn { get; set; }
    public bool TermsAndConditionsAccepted { get; set; }
    public bool PrivacyPolicyAccepted { get; set; }

    public static UserUpdatedDomainEvent FromAggregateRoot(User entity)
        => new()
        {
            EventName = nameof(UserUpdatedDomainEvent),
            Id = entity.Id,
            UserId = entity.Id,
            FirstName = entity.FirstName!,
            LastName = entity.LastName!,
            Email = entity.Email.Value,
            PreferredCurrencyId = entity.PreferredCurrencyId,
            PreferredLanguageId = entity.PreferredLanguageId,
            MarketingOptIn = entity.MarketingOptIn,
            TermsAndConditionsAccepted = entity.TermsAndConditionsAccepted,
            PrivacyPolicyAccepted = entity.PrivacyPolicyAccepted
        };
}
