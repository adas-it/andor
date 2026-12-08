namespace Andor.Users.Application.Messages;

/// <summary>
/// Published to the "request-identity-user" queue after a User is provisioned, so
/// <c>Andor.Identity.Service</c> can create its Identity/credentials row. Per ADR-0006, the receiver
/// declares its own local type for this rather than referencing this one directly.
/// </summary>
public sealed record IdentityProvisioningRequested(
    Guid UserId, string Email, string Name, string? PasswordSetupTicketHash, DateTime? PasswordSetupTicketExpiresAt);

/// <summary>
/// Published to the "request-account-creation" queue after a User is provisioned, so
/// <c>Andor.Accounts.Service</c> can create the user's default Account. Per ADR-0006, the
/// receiver declares its own local type for this rather than referencing this one directly.
/// For a sign-up from an invite link, <paramref name="InviteId"/> is accepted for the user and
/// <paramref name="SkipPersonalAccount"/> leaves out the default Account.
/// </summary>
public sealed record AccountProvisioningRequested(Guid UserId, string Email, string Name, Guid? InviteId = null,
    bool SkipPersonalAccount = false, string? Country = null);
