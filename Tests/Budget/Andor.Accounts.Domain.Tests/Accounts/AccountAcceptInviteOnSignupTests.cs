using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>Epic #278: the invite of a user created from its link is accepted by the server, by id, idempotently.</summary>
public class AccountAcceptInviteOnSignupTests
{
    private static readonly DateTime Sent = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static async Task<(Account Account, Guid Owner, Invite Invite)> InvitedAsync()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var owner = account!.Members.First().UserId;
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, owner, utcNow: Sent);
        account.ClearEvents();
        return (account, owner, account.Invites.Single());
    }

    [Fact]
    public async Task Accept_LinksTheNewUser_AddsTheMember_AndRecordsIt()
    {
        var (account, _, invite) = await InvitedAsync();
        var newUser = Guid.NewGuid();

        var result = account.AcceptInviteOnSignup(invite.Id, newUser);

        Assert.True(result.IsSuccess);
        Assert.Equal(newUser, invite.UserId!.Value.Value);
        Assert.True(invite.IsAccepted);
        Assert.False(invite.IsActive);
        Assert.Equal(PermissionType.Editor, account.Members.Single(m => m.UserId == newUser).PermissionType);
        Assert.Contains(account.Events, e => e is AccountMemberInviteAcceptedDomainEvent);
        Assert.DoesNotContain(account.Events, e => e is AccountMemberAddedDomainEvent);
        var line = Assert.Single(account.Events.OfType<AccountChangeDomainEvent>().Select(e => e.AccountHistory).OfType<AccountHistoryEntry>());
        Assert.Equal(AccountEventActions.InviteAccepted, line.Action);
        Assert.Equal(newUser, line.ActorUserId);
    }

    [Fact]
    public async Task Accept_Twice_IsIdempotent()
    {
        var (account, _, invite) = await InvitedAsync();
        var newUser = Guid.NewGuid();
        _ = account.AcceptInviteOnSignup(invite.Id, newUser);
        account.ClearEvents();

        var again = account.AcceptInviteOnSignup(invite.Id, newUser);

        Assert.True(again.IsSuccess);
        Assert.Empty(account.Events);
        Assert.Equal(2, account.Members.Count);
    }

    [Fact]
    public async Task Accept_DoesNotCheckTheExpiry_TheTokenWasCheckedAtSignUp()
    {
        var (account, _, invite) = await InvitedAsync();
        Assert.True(invite.IsExpired(Sent.AddDays(30)));

        var result = account.AcceptInviteOnSignup(invite.Id, Guid.NewGuid());

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Accept_AnInviteOfAnotherUser_Fails()
    {
        var (account, _, invite) = await InvitedAsync();
        _ = account.AcceptInviteOnSignup(invite.Id, Guid.NewGuid());

        var result = account.AcceptInviteOnSignup(invite.Id, Guid.NewGuid());

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.UserNotInvited);
    }

    [Fact]
    public async Task Accept_ACancelledInvite_Fails()
    {
        var (account, owner, invite) = await InvitedAsync();
        _ = account.CancelInvite(invite.Id, owner);

        var result = account.AcceptInviteOnSignup(invite.Id, Guid.NewGuid());

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteNotFound);
    }

    [Fact]
    public async Task Accept_AnUnknownInvite_Fails()
    {
        var (account, _, _) = await InvitedAsync();

        var result = account.AcceptInviteOnSignup(InviteId.New(), Guid.NewGuid());

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteNotFound);
    }

    [Fact]
    public async Task Accept_BySomeoneWhoIsAlreadyAMember_Fails()
    {
        var (account, owner, invite) = await InvitedAsync();
        var member = UserId.New();
        _ = account.LinkMember(new User { Id = member }, PermissionType.Viewer, owner);
        account.ResetNotifications();

        var result = account.AcceptInviteOnSignup(invite.Id, member.Value);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.UserAlreadyMember);
        Assert.False(invite.IsAccepted);
    }

    [Fact]
    public async Task Accept_AUserInviteOfThatUser_Works()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var owner = account!.Members.First().UserId;
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Viewer, owner, utcNow: Sent);

        var result = account.AcceptInviteOnSignup(account.Invites.Single().Id, invited.Value);

        Assert.True(result.IsSuccess);
        Assert.Contains(account.Members, m => m.UserId == invited.Value);
    }
}
