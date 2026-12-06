using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Invites.Errors;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Invites;

public class InviteLifecycleTests
{
    private static Invite NewEmailInvite(PermissionType? permission = null)
    {
        var (result, invite) = Invite.NewForEmail(AccountId.New(), new Email("guest@example.com"), permission ?? PermissionType.Editor);
        Assert.True(result.IsSuccess);
        return invite!;
    }

    private static Invite NewUserInvite()
    {
        var (result, invite) = Invite.NewForUser(AccountId.New(), UserId.New(), PermissionType.Viewer);
        Assert.True(result.IsSuccess);
        return invite!;
    }

    [Fact]
    public void NewInvite_StartsActiveAndNotAccepted()
    {
        var invite = NewEmailInvite(PermissionType.Owner);

        Assert.True(invite.IsActive);
        Assert.False(invite.IsAccepted);
        Assert.Equal(PermissionType.Owner, invite.Permission);
        Assert.False(invite.UserId.HasValue);
    }

    [Fact]
    public void LinkUser_OnEmailInvite_AttachesTheUser()
    {
        var invite = NewEmailInvite();
        var userId = UserId.New();

        var result = invite.LinkUser(userId);

        Assert.True(result.IsSuccess);
        Assert.Equal(userId, invite.UserId);
    }

    [Fact]
    public void LinkUser_WhenAlreadyLinked_Fails()
    {
        var invite = NewUserInvite();
        var originalUser = invite.UserId;

        var result = invite.LinkUser(UserId.New());

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == InviteErrorCode.InviteAlreadyLinkedToUser);
        Assert.Equal(originalUser, invite.UserId);
    }

    [Fact]
    public void LinkUser_OnDeactivatedInvite_Fails()
    {
        var invite = NewEmailInvite();
        _ = invite.Deactivate();

        var result = invite.LinkUser(UserId.New());

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == InviteErrorCode.InviteNotActive);
        Assert.False(invite.UserId.HasValue);
    }

    [Fact]
    public void Accept_WhenLinked_ClosesTheInviteAsAccepted()
    {
        var invite = NewUserInvite();

        var result = invite.Accept();

        Assert.True(result.IsSuccess);
        Assert.True(invite.IsAccepted);
        Assert.False(invite.IsActive);
    }

    [Fact]
    public void Accept_WhenNotLinkedToAUser_Fails()
    {
        var invite = NewEmailInvite();

        var result = invite.Accept();

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == InviteErrorCode.InviteNotLinkedToUser);
        Assert.False(invite.IsAccepted);
        Assert.True(invite.IsActive);
    }

    [Fact]
    public void Accept_OnInactiveInvite_Fails()
    {
        var invite = NewUserInvite();
        _ = invite.Deactivate();

        var result = invite.Accept();

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == InviteErrorCode.InviteNotActive);
        Assert.False(invite.IsAccepted);
    }

    [Fact]
    public void Accept_Twice_FailsTheSecondTimeAndKeepsItAccepted()
    {
        var invite = NewUserInvite();
        _ = invite.Accept();

        var second = invite.Accept();

        Assert.True(second.IsFailure);
        Assert.True(invite.IsAccepted);
    }

    [Fact]
    public void Reject_ClosesTheInviteWithoutAcceptingIt()
    {
        var invite = NewUserInvite();

        var result = invite.Reject();

        Assert.True(result.IsSuccess);
        Assert.False(invite.IsActive);
        Assert.False(invite.IsAccepted);
    }

    [Fact]
    public void Reject_OnInactiveInvite_Fails()
    {
        var invite = NewUserInvite();
        _ = invite.Reject();

        var result = invite.Reject();

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == InviteErrorCode.InviteNotActive);
    }

    [Fact]
    public void Reject_AfterAccepting_Fails()
    {
        var invite = NewUserInvite();
        _ = invite.Accept();

        var result = invite.Reject();

        Assert.True(result.IsFailure);
        Assert.True(invite.IsAccepted);
    }

    [Fact]
    public void Deactivate_ClosesAPendingInvite()
    {
        var invite = NewEmailInvite();

        var result = invite.Deactivate();

        Assert.True(result.IsSuccess);
        Assert.False(invite.IsActive);
    }
}
