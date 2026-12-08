using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.Users;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// Invite validity (Epic #278): an invite and its link last <see cref="Invite.Lifetime"/>; an expired invite frees its
/// seat and can be resent with a new token. A user created from the invite link gets the invite accepted by the server.
/// </summary>
public partial class Account
{
    /// <summary>
    /// "Reenviar": a new token (the previous link stops working), a new validity period and the notice again. Works for
    /// pending and expired invites. An expired invite gave its seat back, so it needs a free seat again. (A newer invite
    /// to the same person retires the expired one, so there is never a second open invite to check against.)
    /// </summary>
    public DomainResult ResendInvite(InviteId inviteId, Guid userId, LimitValue? memberLimit = null, InviteNotice? notice = null,
        DateTime? utcNow = null, Action<string>? tokenIssued = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        ValidateMember(userId);

        var invite = _invites.FirstOrDefault(x => x.Id == inviteId);
        if (invite is null || !invite.IsOpen)
        {
            AddNotification(nameof(Invite), AccountErrorMessages.InviteNotFound, AccountErrorCode.InviteNotFound);
            return Validate();
        }

        ValidateOwnerGrant(invite.Permission, userId);

        if (invite.IsExpired(now))
        {
            EnsureWithinPlanLimit(EntitlementCatalog.Limits.MembersMax, memberLimit, MemberSeatCountAt(now));
        }

        if (invite.UserId is { } invitedUser && _members.Any(x => x.UserId == invitedUser.Value))
        {
            AddNotification(nameof(Invite), AccountErrorMessages.CannotInviteExistingMember, AccountErrorCode.CannotInviteExistingMember);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var token = invite.IssueToken(now);
        var byUser = invite.Email is null;
        RaiseDomainEvent(AccountMemberInvitedDomainEvent.FromAggregator(this, userId) with
        {
            AccountHistory = History(AccountEventKinds.Members, AccountEventActions.InviteResent, userId, InviteSubject(invite),
                meta: RoleName(invite.Permission), refType: byUser ? "user" : "invite",
                refId: byUser ? invite.UserId!.Value.Value : invite.Id.Value),
        });
        RaiseInviteNotice(invite, notice, token);
        // "Copy link": no notice, the caller hands the link over themselves.
        tokenIssued?.Invoke(token);

        return result;
    }

    /// <summary>
    /// Accepts the invite for a user just created from its link (sign-up from invite). The token was checked when the user
    /// signed up, so the invite is bound by its id and never by a login e-mail, and its expiry is not checked again (it may
    /// pass while the user is being provisioned). Idempotent: an invite already accepted by this user succeeds with no
    /// change, so a redelivered provisioning message is harmless.
    /// </summary>
    public DomainResult AcceptInviteOnSignup(InviteId inviteId, Guid newUserId)
    {
        var invite = _invites.FirstOrDefault(x => x.Id == inviteId);
        if (invite is null)
        {
            AddNotification(nameof(Invite), AccountErrorMessages.InviteNotFound, AccountErrorCode.InviteNotFound);
            return Validate();
        }

        if (invite.UserId is { } linked)
        {
            if (linked.Value != newUserId)
            {
                AddNotification(nameof(newUserId), AccountErrorMessages.UserNotInvited, AccountErrorCode.UserNotInvited);
                return Validate();
            }

            if (invite.IsAccepted)
            {
                return DomainResult.Success();
            }
        }

        if (!invite.IsOpen)
        {
            AddNotification(nameof(Invite), AccountErrorMessages.InviteNotFound, AccountErrorCode.InviteNotFound);
            return Validate();
        }

        if (_members.Any(x => x.UserId == newUserId))
        {
            AddNotification(nameof(User), AccountErrorMessages.UserAlreadyMember, AccountErrorCode.UserAlreadyMember);
            return Validate();
        }

        if (!invite.UserId.HasValue)
        {
            var linkedNow = invite.LinkUser(UserId.Load(newUserId));
            if (linkedNow.IsFailure)
            {
                return linkedNow;
            }
        }

        var result = invite.Accept();
        if (result.IsFailure)
        {
            return result;
        }

        AddMemberRecord(new User { Id = UserId.Load(newUserId) }, invite.Permission);
        RaiseDomainEvent(AccountMemberInviteAcceptedDomainEvent.FromAggregator(this, invite.Id.Value, newUserId, newUserId) with
        {
            AccountHistory = History(AccountEventKinds.Members, AccountEventActions.InviteAccepted, newUserId,
                meta: RoleName(invite.Permission), refType: "user", refId: newUserId),
        });

        return result;
    }

    /// <summary>The same person: the same address for e-mail invites, the same user for user invites.</summary>
    private static bool SameInvitee(Invite candidate, UserId? userId, Email? email)
        => email is not null
            ? candidate.Email is not null && candidate.Email.Value.Equals(email.Value, StringComparison.OrdinalIgnoreCase)
            : userId is { } id && candidate.UserId.HasValue && candidate.UserId.Value == id;

    /// <summary>A new invite to the same person replaces the expired ones, so only one of them can still be resent.</summary>
    private void RetireExpiredInvites(UserId? userId, Email? email, DateTime utcNow)
    {
        foreach (var expired in _invites.Where(x => x.IsOpen && x.IsExpired(utcNow) && SameInvitee(x, userId, email)).ToList())
        {
            _ = expired.Deactivate();
        }
    }
}
