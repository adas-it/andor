namespace Andor.Users.Contracts.Requests;

/// <summary>
/// "request-user-provisioning" queue payload. No password travels here: only the SHA-256 of the one-time ticket the
/// browser later uses to set the first password directly on Identity.
/// </summary>
public sealed record UserProvisioningRequestMessage(
    Guid UserId,
    string Name,
    string Email,
    string? PasswordSetupTicketHash,
    DateTime? PasswordSetupTicketExpiresAt,
    Guid PreferredLanguageId,
    Guid? PreferredCurrencyId,
    bool MarketingOptIn,
    bool TermsAndConditionsAccepted,
    bool PrivacyPolicyAccepted);
