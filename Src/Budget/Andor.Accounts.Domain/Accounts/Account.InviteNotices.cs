using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// Who invited and where the invitee answers; given by the application layer (names and the app URL are not part of
/// the aggregate). <see cref="InvitesUrl"/> is the absolute address of the invites page, e.g. https://app/invites;
/// <see cref="JoinUrl"/> the public page that opens an invite by its token, e.g. https://app/convite.
/// </summary>
public sealed record InviteNotice(string InviterName, string InviterInitials, string? InviterEmail, string InvitesUrl,
    string? JoinUrl = null, string? Message = null);

/// <summary>
/// Goes to Communications' "request-notification" queue (key <c>ServiceBus:Queues:RequestNotification</c>; shape of its
/// <c>RequestNotificationInput</c>), type
/// <c>account_invite</c>. Each invite notice is two requests: the e-mail, whose <c>&lt;accept_url&gt;</c> carries the
/// secret token, and the In-app notice (only delivered when the address belongs to a registered user), whose values never
/// carry the token, since the In-app values are returned by the inbox API. <c>UserId</c> is the invitee when the invite
/// names a user; otherwise <see cref="RecipientEmail"/> is set and Communications resolves the user by it.
/// </summary>
public sealed record AccountMemberInviteNoticeDomainEvent : DomainEvent, IQueueRoutedDomainEvent
{
    public const string Queue = "RequestNotification";
    public const string NotificationType = "account_invite";

    public string QueueName => Queue;

    public string Type { get; init; } = NotificationType;
    public string? RecipientEmail { get; init; }
    public Dictionary<string, string> Values { get; init; } = [];
    public string? IdempotencyKey { get; init; }
    public string Trigger { get; init; } = "accounts.invite";
    public List<string>? Channels { get; init; } = ["email", "in_app"];
}

public partial class Account
{
    public const string EmailChannel = "email";
    public const string InAppChannel = "in_app";

    /// <summary>
    /// Raises the e-mail and the In-app notice of an invite that was just sent or resent. <paramref name="token"/> is the
    /// clear token of this sending: it only goes into the e-mail link. The idempotency keys change with every sending, so
    /// a resend is delivered again while a redelivered event is not.
    /// </summary>
    private void RaiseInviteNotice(Invite invite, InviteNotice? notice, string? token)
    {
        if (notice is null)
        {
            return;
        }

        var answerUrl = $"{notice.InvitesUrl.TrimEnd('/')}?invite={invite.Id.Value:D}&account={Id.Value:D}";
        var sending = $"account-invite:{invite.Id.Value:N}:{invite.ExpiresAt.Ticks}";

        var email = NoticeValues(invite, notice, answerUrl);
        // What the inviter wrote: only in the e-mail, which encodes it. Empty when there is none.
        email["<personal_message>"] = notice.Message ?? string.Empty;
        if (token is not null && !string.IsNullOrWhiteSpace(notice.JoinUrl))
        {
            email["<accept_url>"] = $"{notice.JoinUrl.TrimEnd('/')}?token={token}";
        }

        RaiseDomainEvent(NoticeEvent(invite, sending, EmailChannel, email));
        RaiseDomainEvent(NoticeEvent(invite, $"{sending}:{InAppChannel}", InAppChannel, NoticeValues(invite, notice, answerUrl)));
    }

    private AccountMemberInviteNoticeDomainEvent NoticeEvent(Invite invite, string idempotencyKey, string channel,
        Dictionary<string, string> values) => new()
    {
        Id = Id.Value,
        EventName = nameof(AccountMemberInviteNoticeDomainEvent),
        UserId = invite.UserId?.Value ?? Guid.Empty,
        RecipientEmail = invite.Email?.Value,
        IdempotencyKey = idempotencyKey,
        Channels = [channel],
        Values = values,
    };

    private Dictionary<string, string> NoticeValues(Invite invite, InviteNotice notice, string answerUrl) => new()
    {
        ["<inviter_name>"] = FirstName(notice.InviterName),
        ["<inviter_full_name>"] = notice.InviterName,
        ["<inviter_initials>"] = notice.InviterInitials,
        ["<inviter_email>"] = notice.InviterEmail ?? string.Empty,
        ["<account_name>"] = Name?.Value ?? string.Empty,
        // One per template language: the invitee's language is only known when the message is rendered.
        ["<access_level>"] = AccessLevelName(invite.Permission, "br"),
        ["<access_level_en>"] = AccessLevelName(invite.Permission, "en"),
        ["<access_level_es>"] = AccessLevelName(invite.Permission, "es"),
        // Ids for the In-app message: the bell answers the invite right there.
        ["<invite_id>"] = invite.Id.Value.ToString("D"),
        ["<account_id>"] = Id.Value.ToString("D"),
        ["<accept_url>"] = $"{answerUrl}&answer=accept",
        ["<decline_url>"] = $"{answerUrl}&answer=decline",
    };

    /// <summary>
    /// The invite belongs to <paramref name="userId"/>: it names that user, or it was sent to
    /// <paramref name="userEmail"/> (the caller's login e-mail) and is linked to the user now.
    /// </summary>
    private bool ClaimInvite(Invite invite, Guid userId, string? userEmail)
    {
        if (invite.UserId.HasValue)
        {
            return invite.UserId.Value.Value == userId;
        }

        if (string.IsNullOrWhiteSpace(userEmail) || invite.Email is null
            || !invite.Email.Value.Equals(userEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Link only an invite that can still be answered by someone who is not a member yet, so a refused answer
        // never leaves the in-memory aggregate with a link.
        if (!invite.IsActive || invite.IsAccepted || _members.Any(x => x.UserId.Equals(userId)))
        {
            return false;
        }

        return invite.LinkUser(Users.ValueObjects.UserId.Load(userId)).IsSuccess;
    }

    private static string FirstName(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? name : parts[0];
    }

    private static string AccessLevelName(PermissionType permission, string language) => (permission.Key, language) switch
    {
        (3, "br") => "Proprietário",
        (3, "es") => "Propietario",
        (3, _) => "Owner",
        (2, _) => "Editor",
        (1, "br") => "Leitor",
        (1, "es") => "Lector",
        (1, _) => "Viewer",
        _ => permission.Name,
    };
}
