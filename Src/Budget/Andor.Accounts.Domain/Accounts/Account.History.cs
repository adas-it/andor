using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// The account's history (spec configuracoes-conta): every change of the account, its members and its classification
/// records an <see cref="AccountEvent"/>, saved by the repository in the same unit of work. Also the member operations
/// of the settings modal (cancel invite, change role, leave).
/// </summary>
public partial class Account
{
    private readonly List<AccountEvent> _history = [];

    /// <summary>History entries not saved yet (the repository adds them on persist and clears them).</summary>
    public IReadOnlyList<AccountEvent> PendingHistory => _history;

    public void ClearPendingHistory() => _history.Clear();

    private void Record(string kind, string action, Guid? actor, string? subject = null, IReadOnlyList<AccountEventDiff>? diffs = null,
        string? meta = null, string? refType = null, Guid? refId = null)
        => _history.Add(AccountEvent.New(Id.Value, actor, kind, action, subject, diffs, meta, refType, refId, DateTime.UtcNow));

    private static void Diff(List<AccountEventDiff> diffs, string field, string? from, string? to)
    {
        if (!string.Equals(from ?? string.Empty, to ?? string.Empty, StringComparison.Ordinal))
        {
            diffs.Add(new AccountEventDiff(field, from, to));
        }
    }

    private static string? InviteSubject(Invite invite) => invite.Email?.Value ?? invite.UserId?.Value.ToString();

    /// <summary>A member of a role: "Owner"/"Editor"/"Viewer" key name, as the front translates it.</summary>
    private static string RoleName(PermissionType role) => role.Name;

    /// <summary>"Cancelar convite": the invite stops being valid; only pending invites.</summary>
    public DomainResult CancelInvite(InviteId inviteId, Guid userId)
    {
        ValidateMember(userId);
        var invite = _invites.FirstOrDefault(x => x.Id == inviteId);
        if (invite is null || !invite.IsActive || invite.IsAccepted)
        {
            AddNotification(nameof(Invite), AccountErrorMessages.InviteNotFound, AccountErrorCode.InviteNotFound);
        }

        if (invite is not null)
        {
            ValidateOwnerGrant(invite.Permission, userId);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var deactivated = invite!.Deactivate();
        if (deactivated.IsFailure)
        {
            return deactivated;
        }

        RaiseDomainEvent(AccountMemberInviteDeclinedDomainEvent.FromAggregator(this, invite.Id.Value, invite.UserId?.Value ?? Guid.Empty, userId));
        Record(AccountEventKinds.Members, AccountEventActions.InviteCancelled, userId, InviteSubject(invite), refType: "invite",
            refId: invite.Id.Value);
        return result;
    }

    /// <summary>Changes a member's role. Only an Owner grants or takes the Owner role; the last Owner stays Owner.</summary>
    public DomainResult ChangeMemberRole(Guid memberUserId, PermissionType role, Guid userId)
    {
        ValidateMember(userId);
        var member = _members.FirstOrDefault(x => x.UserId == memberUserId);
        if (member is null)
        {
            AddNotification(nameof(User), AccountErrorMessages.UserNotMember, AccountErrorCode.UserNotMember);
        }

        if (role == PermissionType.Undefined || role is null)
        {
            AddNotification(nameof(PermissionType), AccountErrorMessages.UserNotMember, AccountErrorCode.UserNotMember);
        }

        if (member is not null && (role == PermissionType.Owner || member.PermissionType == PermissionType.Owner))
        {
            ValidateOwnerGrant(PermissionType.Owner, userId);
            if (member.PermissionType == PermissionType.Owner && role != PermissionType.Owner &&
                _members.Count(x => x.PermissionType == PermissionType.Owner) <= 1)
            {
                AddNotification(nameof(User), AccountErrorMessages.AccountShouldHaveOneOwner, AccountErrorCode.AccountShouldHaveOneOwner);
            }
        }

        var result = Validate();
        if (result.IsFailure || member!.PermissionType == role)
        {
            return result;
        }

        var before = member.PermissionType;
        member.PermissionType = role!;
        RaiseDomainEvent(AccountMemberAddedDomainEvent.FromAggregator(this, userId));
        Record(AccountEventKinds.Members, AccountEventActions.RoleChanged, userId, refType: "user", refId: memberUserId,
            diffs: [new AccountEventDiff("role", RoleName(before), RoleName(role!))]);
        return result;
    }

    /// <summary>"Sair da conta": a member removes themselves; the last Owner cannot leave (delete or hand over first).</summary>
    public DomainResult Leave(Guid userId)
    {
        var member = _members.FirstOrDefault(x => x.UserId == userId);
        if (member is null)
        {
            AddNotification(nameof(User), AccountErrorMessages.UserNotMember, AccountErrorCode.UserNotMember);
        }
        else if (member.PermissionType == PermissionType.Owner && _members.Count(x => x.PermissionType == PermissionType.Owner) <= 1)
        {
            AddNotification(nameof(User), AccountErrorMessages.AccountShouldHaveOneOwner, AccountErrorCode.AccountShouldHaveOneOwner);
        }
        else if (BillingOwnerUserId == userId)
        {
            // ADR-0010: the account runs on this person's plan
            AddNotification(nameof(User), AccountErrorMessages.BillingOwnerCannotLeave, AccountErrorCode.BillingOwnerCannotLeave);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        _ = _members.Remove(member!);
        RaiseDomainEvent(AccountMemberRemovedDomainEvent.FromAggregator(this, userId));
        Record(AccountEventKinds.Members, AccountEventActions.Left, userId, refType: "user", refId: userId);
        return result;
    }

    /// <summary>The import of a file: one history item for the whole batch ("importou N movimentos de {arquivo}").</summary>
    public void RecordImport(Guid batchId, int count, int skipped, string fileName, Guid userId)
        => Record(AccountEventKinds.Import, AccountEventActions.Imported, userId, fileName, meta: $"{count}|{skipped}", refType: "import",
            refId: batchId);
}
