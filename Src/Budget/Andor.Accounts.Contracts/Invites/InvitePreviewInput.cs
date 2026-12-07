namespace Andor.Accounts.Contracts.Invites;

/// <summary>
/// <c>POST v1/invites/preview</c>: the secret token of the invite e-mail link. It goes in the body, never in the URL, so it
/// does not end up in access logs.
/// </summary>
public record InvitePreviewInput(string? Token);
