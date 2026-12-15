namespace Andor.Onboarding.Service.Consumers;

/// <summary>
/// The "request-user-provisioning" queue payload as Onboarding sends it. Owned by this module: only the JSON shape is
/// shared with Users (ADR-0006), never its Contracts project. No password travels here: only the SHA-256 of the
/// one-time ticket the browser later uses to set the first password directly on Identity.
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
