namespace Andor.Onboarding.Application.Interfaces;

/// <summary>What Accounts says about the token of an invite link.</summary>
public enum InviteLinkStatus
{
    Valid,
    Invalid,
    Expired,
    Used,

    /// <summary>Accounts could not answer (down, timeout, throttled): nothing can be concluded about the token.</summary>
    Unavailable,
}

/// <summary>The invite of a link token. <see cref="Email"/> is null for an invite that names an existing user.</summary>
public sealed record InviteLink(InviteLinkStatus Status, Guid InviteId = default, Guid AccountId = default, string? Email = null)
{
    public static InviteLink Of(InviteLinkStatus status) => new(status);
}

/// <summary>
/// Validates the token of an invite e-mail link with Accounts (its anonymous <c>POST v1/invites/preview</c>), so a
/// sign-up from an invite needs no shared secret: the token itself is the proof.
/// </summary>
public interface IInviteLinkClient
{
    Task<InviteLink> CheckAsync(string token, CancellationToken cancellationToken);
}
