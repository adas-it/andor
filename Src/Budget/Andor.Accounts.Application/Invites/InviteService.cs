using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Application.Invites;

/// <summary>Where the app (Kenobi) lives, for links that leave the API, such as the invite e-mail.</summary>
public sealed class AppLinkOptions
{
    public const string SectionName = "App";

    /// <summary>Absolute URL of the web app, e.g. https://app.example.com. Empty = relative links.</summary>
    public string PublicUrl { get; set; } = string.Empty;

    public string InvitesPath { get; set; } = "/invites";

    /// <summary>Public page that opens an invite by the token of its e-mail link (sign-up from the invite).</summary>
    public string JoinPath { get; set; } = "/convite";
}

/// <summary>An active invite of a user, with what the invites page shows.</summary>
public sealed record PendingInvite(Guid InviteId, Guid AccountId, string AccountName, PermissionType Permission,
    Guid? InvitedBy, DateTime? InvitedAt);

/// <summary>An invite found by the hash of its link token, with what the preview shows.</summary>
public sealed record InviteByToken(Guid InviteId, Guid AccountId, string AccountName, string? Email, PermissionType Permission,
    bool IsActive, bool IsAccepted, DateTime ExpiresAt, Guid? SentBy);

/// <summary>Read side of the invitee: invites by user id or by the login e-mail (email invites not linked yet).</summary>
public interface IInviteReadRepository
{
    /// <summary>The invite whose <c>TokenHash</c> is <paramref name="tokenHash"/>; null when none, or its account was deleted.</summary>
    Task<InviteByToken?> ByTokenHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>The account of an invite, when the invite exists and the account was not deleted.</summary>
    Task<Guid?> AccountOfAsync(Guid inviteId, CancellationToken cancellationToken);

    /// <summary>Invites still pending at <paramref name="utcNow"/> (active, not accepted, not expired).</summary>
    Task<IReadOnlyList<PendingInvite>> PendingForAsync(Guid userId, string? email, DateTime utcNow, CancellationToken cancellationToken);
}

public interface IInviteService
{
    /// <summary>What the invite notice says about the inviter and where the invitee answers.</summary>
    Task<InviteNotice> NoticeAsync(Guid inviterId, string? inviterEmail, CancellationToken cancellationToken);

    /// <summary>Whether the address already belongs to a member (known once that member used the app).</summary>
    Task<bool> IsMemberEmailAsync(Guid accountId, string email, CancellationToken cancellationToken);

    /// <summary>"Convites" page: pending invites of the caller.</summary>
    Task<IReadOnlyList<MyInviteOutput>> MineAsync(Guid userId, string? email, CancellationToken cancellationToken);

    /// <summary>
    /// The invite of an e-mail link, by its secret token (anonymous). Fails with <c>16113</c> for an unknown token or a
    /// declined/cancelled invite, <c>16114</c> for an expired one and <c>16115</c> for one already accepted.
    /// </summary>
    Task<ApplicationResult<InvitePreviewOutput?>> PreviewAsync(string? token, CancellationToken cancellationToken);
}

public sealed class InviteService(
    IInviteReadRepository invites,
    IMemberProfileRepository profiles,
    IOptions<AppLinkOptions> links,
    ILogger<InviteService> logger,
    TimeProvider clock) : IInviteService
{
    public async Task<InviteNotice> NoticeAsync(Guid inviterId, string? inviterEmail, CancellationToken cancellationToken)
    {
        var profile = (await profiles.GetManyAsync([inviterId], cancellationToken)).GetValueOrDefault(inviterId);
        var name = profile?.Name ?? MemberProfile.Unknown;
        var initials = profile?.Initials ?? MemberProfile.InitialsOf(name);

        var options = links.Value;
        if (string.IsNullOrWhiteSpace(options.PublicUrl))
        {
            logger.LogWarning("App:PublicUrl is not set; the invite e-mail gets a relative link.");
        }

        var url = $"{options.PublicUrl.TrimEnd('/')}/{options.InvitesPath.TrimStart('/')}";
        var joinUrl = $"{options.PublicUrl.TrimEnd('/')}/{options.JoinPath.TrimStart('/')}";
        return new InviteNotice(name, initials, string.IsNullOrWhiteSpace(inviterEmail) ? null : inviterEmail.Trim(), url, joinUrl);
    }

    public Task<bool> IsMemberEmailAsync(Guid accountId, string email, CancellationToken cancellationToken)
        => profiles.IsMemberEmailAsync(accountId, email, cancellationToken);

    /// <summary>Longer input is not a token: refused before it is hashed or looked up.</summary>
    internal const int MaxTokenLength = 128;

    public async Task<ApplicationResult<InvitePreviewOutput?>> PreviewAsync(string? token, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<InvitePreviewOutput?>.Success();
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
        {
            return response.AddError(AccountErrors.InviteTokenInvalid());
        }

        var invite = await invites.ByTokenHashAsync(Invite.HashToken(token.Trim()), cancellationToken);
        if (invite is null)
        {
            return response.AddError(AccountErrors.InviteTokenInvalid());
        }

        if (invite.IsAccepted)
        {
            return response.AddError(AccountErrors.InviteTokenUsed());
        }

        if (!invite.IsActive)
        {
            return response.AddError(AccountErrors.InviteTokenInvalid());
        }

        if (clock.GetUtcNow().UtcDateTime >= invite.ExpiresAt)
        {
            return response.AddError(AccountErrors.InviteTokenExpired());
        }

        var inviter = invite.SentBy is { } sentBy ? (await profiles.GetManyAsync([sentBy], cancellationToken)).GetValueOrDefault(sentBy) : null;
        return response.SetData(new InvitePreviewOutput(invite.InviteId, invite.AccountId, invite.AccountName, inviter?.Name,
            invite.Email, invite.Permission.Key, invite.Permission.Name, invite.ExpiresAt));
    }

    public async Task<IReadOnlyList<MyInviteOutput>> MineAsync(Guid userId, string? email, CancellationToken cancellationToken)
    {
        var pending = await invites.PendingForAsync(userId, email, clock.GetUtcNow().UtcDateTime, cancellationToken);
        if (pending.Count == 0)
        {
            return [];
        }

        var inviterIds = pending.Where(x => x.InvitedBy.HasValue).Select(x => x.InvitedBy!.Value).Distinct().ToList();
        var names = await profiles.GetManyAsync(inviterIds, cancellationToken);

        return pending
            .OrderByDescending(x => x.InvitedAt)
            .Select(x =>
            {
                var inviter = x.InvitedBy is { } id ? names.GetValueOrDefault(id) : null;
                return new MyInviteOutput(x.InviteId, x.AccountId, x.AccountName, x.Permission.Key, x.Permission.Name,
                    inviter?.Name, inviter?.Initials, x.InvitedAt);
            })
            .ToList();
    }
}
