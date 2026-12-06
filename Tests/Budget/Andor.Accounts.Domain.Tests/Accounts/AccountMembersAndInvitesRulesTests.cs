using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountMembersAndInvitesRulesTests
{
    [Fact]
    public async Task LinkingAnExistingMember_Fails()
    {
        var (account, _, memberId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Editor, cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account.Members.First(m => m.PermissionType == PermissionType.Owner).UserId;

        var result = account.LinkMember(new User { Id = memberId }, PermissionType.Viewer, ownerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.UserAlreadyMember));
        Assert.Equal(2, account.Members.Count);
    }

    [Fact]
    public async Task RemovingSomeoneWhoIsNotAMember_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.RemoveMember(new User { Id = Guid.NewGuid() }, ownerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.UserNotMember));
        Assert.Single(account.Members);
    }

    [Fact]
    public async Task InvitingNobody_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.InviteMemberByUser(default, PermissionType.Viewer, ownerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.InviteCannotBeNull));
        Assert.Empty(account.Invites);
    }

    [Fact]
    public async Task InvitingAUserWhoIsAlreadyAMember_Fails()
    {
        var (account, ownerId, memberId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Editor, cancellationToken: TestContext.Current.CancellationToken);

        var result = account.InviteMemberByUser(UserId.Load(memberId), PermissionType.Viewer, ownerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.CannotInviteExistingMember));
        Assert.Empty(account.Invites);
    }

    [Fact]
    public async Task InvitingAUserTwiceWhileTheFirstInviteIsPending_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        var invited = UserId.New();
        Assert.True(account.InviteMemberByUser(invited, PermissionType.Viewer, ownerId).IsSuccess);

        var again = account.InviteMemberByUser(invited, PermissionType.Editor, ownerId);

        Assert.Contains(again.Errors, e => e.Error.Equals(AccountErrorCode.InviteAlreadyExists));
        Assert.Single(account.Invites);
    }

    [Fact]
    public async Task InvitingAnEmailTwiceWhileTheFirstInviteIsPending_Fails_IgnoringCase()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        Assert.True(account.InviteMemberByEmail(new Email("Guest@Example.com"), PermissionType.Viewer, ownerId).IsSuccess);

        var again = account.InviteMemberByEmail(new Email("guest@example.com"), PermissionType.Viewer, ownerId);

        Assert.Contains(again.Errors, e => e.Error.Equals(AccountErrorCode.InviteAlreadyExists));
        Assert.Single(account.Invites);
    }

    [Fact]
    public async Task LinkingAnEmailThatWasNeverInvited_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.LinkUserToInvite(new Email("nobody@example.com"), UserId.New(), ownerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.InviteNotFound));
    }

    [Fact]
    public async Task RespondingToAnUnknownInvite_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);

        var accept = account!.RespondInvite(InviteId.New(), Guid.NewGuid());
        var reject = account.RejectInvite(InviteId.New(), Guid.NewGuid());

        Assert.Contains(accept.Errors, e => e.Error.Equals(AccountErrorCode.InviteNotFound));
        Assert.Contains(reject.Errors, e => e.Error.Equals(AccountErrorCode.InviteNotFound));
        Assert.Single(account.Members);
    }

    [Fact]
    public async Task AnInviteCannotBeAnsweredByAnotherUser()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Editor, ownerId);
        var invite = account.Invites.Single();
        var stranger = Guid.NewGuid();

        var accept = account.RespondInvite(invite.Id, stranger);
        var reject = account.RejectInvite(invite.Id, stranger);

        Assert.Contains(accept.Errors, e => e.Error.Equals(AccountErrorCode.UserNotInvited));
        Assert.Contains(reject.Errors, e => e.Error.Equals(AccountErrorCode.UserNotInvited));
        Assert.True(invite.IsActive);
        Assert.Single(account.Members);
    }

    [Fact]
    public async Task RejectingAnInvite_ClosesItWithoutAddingAMember()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Editor, ownerId);
        var invite = account.Invites.Single();

        var result = account.RejectInvite(invite.Id, invited.Value);

        Assert.True(result.IsSuccess);
        Assert.False(invite.IsActive);
        Assert.False(invite.IsAccepted);
        Assert.Single(account.Members);
    }
}
