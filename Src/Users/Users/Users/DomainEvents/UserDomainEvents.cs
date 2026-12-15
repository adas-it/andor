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

/// <summary>
/// Asks Identity (queue "request-identity-user") to create the credentials row of a provisioned user. Routed through the
/// outbox, so the request commits with the user. No password travels here: only the SHA-256 of the one-time ticket the
/// browser later uses to set the first password. Per ADR-0006 the receiver declares its own local type for it.
/// </summary>
public record IdentityProvisioningRequested : DomainEvent, IQueueRoutedDomainEvent
{
    public const string Queue = "IdentityProvisioning";

    public string QueueName => Queue;

    public string Email { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? PasswordSetupTicketHash { get; init; }
    public DateTime? PasswordSetupTicketExpiresAt { get; init; }
}

/// <summary>
/// Asks Accounts (queue "request-account-creation") to create the default Account of a provisioned user. Routed through
/// the outbox. For a sign-up from an invite link, <see cref="InviteId"/> is accepted for the user and
/// <see cref="SkipPersonalAccount"/> leaves out the default Account.
/// </summary>
public record AccountProvisioningRequested : DomainEvent, IQueueRoutedDomainEvent
{
    public const string Queue = "AccountProvisioning";

    public string QueueName => Queue;

    public string Email { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public Guid? InviteId { get; init; }
    public bool SkipPersonalAccount { get; init; }
    public string? Country { get; init; }
}
