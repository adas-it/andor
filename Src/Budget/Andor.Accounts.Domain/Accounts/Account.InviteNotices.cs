using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// Who invited and where the invitee answers; given by the application layer (names and the app URL are not part of
/// the aggregate). <see cref="InvitesUrl"/> is the absolute address of the invites page, e.g. https://app/convites.
/// </summary>
public sealed record InviteNotice(string InviterName, string InviterInitials, string? InviterEmail, string InvitesUrl);

/// <summary>
/// Goes to Communications' "request-notification" queue (key <c>ServiceBus:Queues:RequestNotification</c>; shape of its
/// <c>RequestNotificationInput</c>), type
/// <c>account_invite</c>: the e-mail to the invitee and, when the address belongs to a registered user, the In-app
/// notice. <c>UserId</c> is the invitee when the invite names a user; otherwise <see cref="RecipientEmail"/> is set and
/// Communications resolves the user by it.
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
    private void RaiseInviteNotice(Invite invite, InviteNotice? notice)
    {
        if (notice is null)
        {
            return;
        }

        var answerUrl = $"{notice.InvitesUrl.TrimEnd('/')}?invite={invite.Id.Value:D}&account={Id.Value:D}";
        RaiseDomainEvent(new AccountMemberInviteNoticeDomainEvent
        {
            Id = Id.Value,
            EventName = nameof(AccountMemberInviteNoticeDomainEvent),
            UserId = invite.UserId?.Value ?? Guid.Empty,
            RecipientEmail = invite.Email?.Value,
            IdempotencyKey = $"account-invite:{invite.Id.Value:N}",
            Values = new Dictionary<string, string>
            {
                ["<inviter_name>"] = FirstName(notice.InviterName),
                ["<inviter_full_name>"] = notice.InviterName,
                ["<inviter_initials>"] = notice.InviterInitials,
                ["<inviter_email>"] = notice.InviterEmail ?? string.Empty,
                ["<account_name>"] = Name?.Value ?? string.Empty,
                ["<access_level>"] = AccessLevelName(invite.Permission),
                // Ids for the In-app message: the bell answers the invite right there.
                ["<invite_id>"] = invite.Id.Value.ToString("D"),
                ["<account_id>"] = Id.Value.ToString("D"),
                ["<accept_url>"] = $"{answerUrl}&answer=accept",
                ["<decline_url>"] = $"{answerUrl}&answer=decline",
            },
        });
    }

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

    /// <summary>The access level in the e-mail (the invitee's language is unknown here; Portuguese like the app).</summary>
    private static string AccessLevelName(PermissionType permission) => permission.Key switch
    {
        3 => "Proprietário",
        2 => "Editor",
        1 => "Leitor",
        _ => permission.Name,
    };
}
