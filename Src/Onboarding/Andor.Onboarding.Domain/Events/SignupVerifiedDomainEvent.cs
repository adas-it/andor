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

    /// <summary>Optional: the currency is no longer collected at signup.</summary>
    public Guid? PreferredCurrencyId { get; init; }
    public required bool MarketingOptIn { get; init; }
    public required bool TermsAndConditionsAccepted { get; init; }
    public required bool PrivacyPolicyAccepted { get; init; }

    public static SignupVerifiedDomainEvent FromSignupRequest(SignupRequest request, Guid userId,
        string passwordSetupTicketHash, DateTime passwordSetupTicketExpiresAt, bool marketingOptIn,
        bool termsAndConditionsAccepted, bool privacyPolicyAccepted) => new()
        {
            EventName = nameof(SignupVerifiedDomainEvent),
            Id = request.Id.Value,
            UserId = userId,
            Name = request.Name,
            Email = request.Email,
            PasswordSetupTicketHash = passwordSetupTicketHash,
            PasswordSetupTicketExpiresAt = passwordSetupTicketExpiresAt,
            PreferredLanguageId = request.PreferredLanguageId,
            PreferredCurrencyId = request.PreferredCurrencyId,
            MarketingOptIn = marketingOptIn,
            TermsAndConditionsAccepted = termsAndConditionsAccepted,
            PrivacyPolicyAccepted = privacyPolicyAccepted,
        };
}
