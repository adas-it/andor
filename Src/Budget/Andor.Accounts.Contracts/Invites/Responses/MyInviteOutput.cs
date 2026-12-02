namespace Andor.Accounts.Contracts.Invites.Responses;

/// <summary>A pending invite of the signed-in user (<c>GET v1/invites/mine</c>).</summary>
public sealed record MyInviteOutput(
    Guid Id,
    Guid AccountId,
    string AccountName,
    int PermissionKey,
    string PermissionName,
    string? InvitedByName,
    string? InvitedByInitials,
    DateTime? InvitedAt);
