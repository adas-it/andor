namespace Andor.Users.Contracts.Requests;

/// <summary>
/// "request-user-provisioning" queue payload. No password travels here: only the SHA-256 of the one-time ticket the
/// browser later uses to set the first password directly on Identity.
/// <para>
/// For a sign-up from an invite link (Epic #278), <paramref name="InviteId"/> is the invite to accept for the new user and
/// <paramref name="SkipPersonalAccount"/> is true. Both are optional: an older sender that omits them gets today's flow.
/// </para>
/// </summary>
public sealed record UserProvisioningRequestMessage(
    Guid UserId,
    string Name,
    string Email,
    string? PasswordSetupTicketHash,
    DateTime? PasswordSetupTicketExpiresAt,
    Guid PreferredLanguageId,
    bool MarketingOptIn,
    bool TermsAndConditionsAccepted,
    bool PrivacyPolicyAccepted,
    Guid? InviteId = null,
    bool SkipPersonalAccount = false,
    string? Country = null);
