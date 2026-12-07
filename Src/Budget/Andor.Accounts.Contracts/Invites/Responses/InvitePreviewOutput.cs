namespace Andor.Accounts.Contracts.Invites.Responses;

/// <summary>
/// A valid invite opened by its link token (<c>POST v1/invites/preview</c>, anonymous). <see cref="Email"/> is the invited
/// address (null for an invite that names an existing user). <see cref="InviterName"/> is who sent or last resent it.
/// </summary>
public sealed record InvitePreviewOutput(
    Guid InviteId,
    Guid AccountId,
    string AccountName,
    string? InviterName,
    string? Email,
    int PermissionKey,
    string PermissionName,
    DateTime ExpiresAt);
