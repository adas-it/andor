using Andor.Foundation.Domain.Events;

namespace Andor.Onboarding.Domain.Events;

public sealed record SignupVerifiedDomainEvent : DomainEvent
{
    public required string Name { get; init; }
    public required string Email { get; init; }

    /// <summary>Lowercase hex SHA-256 of the one-time ticket the browser uses to set the first password on Identity.</summary>
    public required string PasswordSetupTicketHash { get; init; }
    public required DateTime PasswordSetupTicketExpiresAt { get; init; }
    public required Guid PreferredLanguageId { get; init; }

    /// <summary>The person's country; null when an older client did not send it.</summary>
    public string? Country { get; init; }

    public required bool MarketingOptIn { get; init; }
    public required bool TermsAndConditionsAccepted { get; init; }
    public required bool PrivacyPolicyAccepted { get; init; }

    /// <summary>The invite of a sign-up from an invite link, accepted for the new user on provisioning; null otherwise.</summary>
    public Guid? InviteId { get; init; }

    /// <summary>True for a sign-up from an invite: the user joins the invite's account and gets no personal account.</summary>
    public bool SkipPersonalAccount { get; init; }

    public static SignupVerifiedDomainEvent FromSignupRequest(SignupRequest request, Guid userId,
        string passwordSetupTicketHash, DateTime passwordSetupTicketExpiresAt, bool marketingOptIn,
        bool termsAndConditionsAccepted, bool privacyPolicyAccepted, string? country = null) => new()
        {
            EventName = nameof(SignupVerifiedDomainEvent),
            Id = request.Id.Value,
            UserId = userId,
            Name = request.Name.Value ?? string.Empty,
            Email = request.Email,
            PasswordSetupTicketHash = passwordSetupTicketHash,
            PasswordSetupTicketExpiresAt = passwordSetupTicketExpiresAt,
            PreferredLanguageId = request.PreferredLanguageId,
            MarketingOptIn = marketingOptIn,
            TermsAndConditionsAccepted = termsAndConditionsAccepted,
            PrivacyPolicyAccepted = privacyPolicyAccepted,
            Country = country,
            InviteId = request.InviteId,
            SkipPersonalAccount = request.InviteId.HasValue,
        };
}
