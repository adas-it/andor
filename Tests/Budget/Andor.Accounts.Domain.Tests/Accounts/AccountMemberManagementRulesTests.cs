using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users;
using Andor.Accounts.Domain.Users.ValueObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountMemberManagementRulesTests
{
    [Fact]
    public async Task CancellingAPendingInvite_ClosesItAndRaisesTheDeclinedEvent()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        _ = account.InviteMemberByUser(UserId.New(), PermissionType.Editor, ownerId);
        var invite = account.Invites.Single();
        account.ClearEvents();

        var result = account.CancelInvite(invite.Id, ownerId);

        Assert.True(result.IsSuccess);
        Assert.False(invite.IsActive);
        Assert.Single(account.Events.OfType<AccountMemberInviteDeclinedDomainEvent>());
    }

    [Fact]
    public async Task CancellingAnUnknownInvite_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.CancelInvite(InviteId.New(), ownerId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteNotFound);
    }

    [Fact]
    public async Task CancellingAnInviteAlreadyAccepted_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Viewer, ownerId);
        var invite = account.Invites.Single();
        _ = account.RespondInvite(invite.Id, invited.Value);

        var result = account.CancelInvite(invite.Id, ownerId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteNotFound);
        Assert.Equal(2, account.Members.Count);
    }

    [Fact]
    public async Task ChangingTheRoleOfAMember_RecordsTheChangeAndKeepsTheOthers()
    {
        var (account, ownerId, memberId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Viewer, cancellationToken: TestContext.Current.CancellationToken);
        account.ClearEvents();

        var result = account.ChangeMemberRole(memberId, PermissionType.Editor, ownerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(PermissionType.Editor, account.Members.Single(m => m.UserId == memberId).PermissionType);
        Assert.Equal(PermissionType.Owner, account.Members.Single(m => m.UserId == ownerId).PermissionType);
        Assert.NotEmpty(account.Events);
    }

    [Fact]
    public async Task ChangingToTheSameRole_ChangesNothingAndRaisesNothing()
    {
        var (account, ownerId, memberId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Viewer, cancellationToken: TestContext.Current.CancellationToken);
        account.ClearEvents();

        var result = account.ChangeMemberRole(memberId, PermissionType.Viewer, ownerId);

        Assert.True(result.IsSuccess);
        Assert.Empty(account.Events);
    }

    [Fact]
    public async Task ChangingTheRoleOfSomeoneWhoIsNotAMember_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.ChangeMemberRole(Guid.NewGuid(), PermissionType.Editor, ownerId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.UserNotMember);
    }

    [Fact]
    public async Task ChangingToAnUndefinedRole_Fails()
    {
        var (account, ownerId, memberId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Viewer, cancellationToken: TestContext.Current.CancellationToken);

        var result = account.ChangeMemberRole(memberId, PermissionType.Undefined, ownerId);

        Assert.True(result.IsFailure);
        Assert.Equal(PermissionType.Viewer, account.Members.Single(m => m.UserId == memberId).PermissionType);
    }

    [Fact]
    public async Task TheLastOwner_CannotBeDemoted()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.ChangeMemberRole(ownerId, PermissionType.Editor, ownerId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.AccountShouldHaveOneOwner);
        Assert.Equal(PermissionType.Owner, account.Members.Single().PermissionType);
    }

    [Fact]
    public async Task AnOwnerCanBeDemoted_WhenAnotherOwnerRemains()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        var second = Guid.NewGuid();
        _ = account.LinkMember(new User { Id = second }, PermissionType.Owner, ownerId);

        var result = account.ChangeMemberRole(second, PermissionType.Editor, ownerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(PermissionType.Editor, account.Members.Single(m => m.UserId == second).PermissionType);
    }

    [Fact]
    public async Task AMemberCanLeaveTheAccount()
    {
        var (account, _, memberId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Editor, cancellationToken: TestContext.Current.CancellationToken);

        var result = account.Leave(memberId);

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(account.Members, m => m.UserId == memberId);
        Assert.Single(account.Events.OfType<AccountMemberRemovedDomainEvent>());
    }

    [Fact]
    public async Task SomeoneOutsideTheAccount_CannotLeaveIt()
    {
        var (account, _, _) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Editor, cancellationToken: TestContext.Current.CancellationToken);

        var result = account.Leave(Guid.NewGuid());

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.UserNotMember);
        Assert.Equal(2, account.Members.Count);
    }

    [Fact]
    public async Task TheOnlyOwner_CannotLeave()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.Leave(ownerId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.AccountShouldHaveOneOwner);
        Assert.Single(account.Members);
    }

    [Fact]
    public async Task TheBillingOwner_CannotLeaveEvenWhenAnotherOwnerRemains()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;
        _ = account.LinkMember(new User { Id = Guid.NewGuid() }, PermissionType.Owner, ownerId);

        var result = account.Leave(account.BillingOwnerUserId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.BillingOwnerCannotLeave);
        Assert.Equal(2, account.Members.Count);
    }

    [Fact]
    public async Task TheBillingOwner_CannotBeRemovedByAnotherOwner()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var billingOwner = account!.BillingOwnerUserId;
        var otherOwner = Guid.NewGuid();
        _ = account.LinkMember(new User { Id = otherOwner }, PermissionType.Owner, billingOwner);

        var result = account.RemoveMember(new User { Id = billingOwner }, otherOwner);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.BillingOwnerCannotLeave);
        Assert.Equal(2, account.Members.Count);
    }
}
