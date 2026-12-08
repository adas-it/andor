namespace Andor.Onboarding.Domain;

/// <summary>
/// A sign-up from an invite link (Epic #278): the invite Accounts confirmed for the link token, the user id minted for the
/// new user and the SHA-256 of the one-time password setup ticket. The e-mail comes from the invite, so it needs no code.
/// </summary>
public sealed record InviteSignup(
    Guid InviteId,
    Guid UserId,
    string PasswordSetupTicketHash,
    DateTime PasswordSetupTicketExpiresAt,
    bool MarketingOptIn,
    bool TermsAndConditionsAccepted,
    bool PrivacyPolicyAccepted,
    string? Country = null);
