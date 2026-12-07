using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>Invite notice (e-mail + In-app through Communications) and answering an e-mail invite by the login e-mail.</summary>
public class AccountInviteNoticeTests
{
    private static readonly InviteNotice Notice = new("Ana Souza", "AS", "ana@example.com", "https://app.example.com/convites");

    [Fact]
    public async Task InviteMemberByEmail_WithNotice_RaisesNoticeToTheAddress()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerUserId = account!.Members.First().UserId;
        account.ClearEvents();

        var result = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, ownerUserId, notice: Notice);

        Assert.True(result.IsSuccess);
        var notices = account.Events.OfType<AccountMemberInviteNoticeDomainEvent>().ToList();
        Assert.Equal(2, notices.Count);
        var notice = Assert.Single(notices, n => n.Channels!.SequenceEqual(["email"]));
        var inApp = Assert.Single(notices, n => n.Channels!.SequenceEqual(["in_app"]));
        var invite = account.Invites.Single();
        var inviteId = invite.Id.Value;
        Assert.Equal("RequestNotification", notice.QueueName);
        Assert.Equal("account_invite", notice.Type);
        Assert.Equal("bia@example.com", notice.RecipientEmail);
        Assert.Equal("bia@example.com", inApp.RecipientEmail);
        Assert.Equal(Guid.Empty, notice.UserId);
        Assert.Equal($"account-invite:{inviteId:N}:{invite.ExpiresAt.Ticks}", notice.IdempotencyKey);
        Assert.Equal($"{notice.IdempotencyKey}:in_app", inApp.IdempotencyKey);
        Assert.Equal("Ana", notice.Values["<inviter_name>"]);
        Assert.Equal("Ana Souza", notice.Values["<inviter_full_name>"]);
        Assert.Equal("Editor", notice.Values["<access_level>"]);
        Assert.Equal(account.Name!.Value, notice.Values["<account_name>"]);
        Assert.StartsWith($"https://app.example.com/convites?invite={inviteId:D}", notice.Values["<accept_url>"]);
        Assert.EndsWith("answer=accept", notice.Values["<accept_url>"]);
        Assert.EndsWith("answer=decline", notice.Values["<decline_url>"]);
    }

    [Fact]
    public async Task InviteMemberByUser_WithNotice_RaisesNoticeToTheUser()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerUserId = account!.Members.First().UserId;
        var invited = UserId.New();
        account.ClearEvents();

        _ = account.InviteMemberByUser(invited, PermissionType.Viewer, ownerUserId, notice: Notice);

        var notice = Assert.Single(account.Events.OfType<AccountMemberInviteNoticeDomainEvent>(), n => n.Channels!.Contains("email"));
        Assert.Equal(invited.Value, notice.UserId);
        Assert.Null(notice.RecipientEmail);
        Assert.Equal("Leitor", notice.Values["<access_level>"]);
    }

    [Fact]
    public async Task InviteMemberByEmail_WithoutNotice_RaisesNoNotice()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerUserId = account!.Members.First().UserId;
        account.ClearEvents();

        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, ownerUserId);

        Assert.Empty(account.Events.OfType<AccountMemberInviteNoticeDomainEvent>());
    }

    [Fact]
    public async Task InviteMemberByEmail_InviterOwnLoginEmail_IsRefused()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerUserId = account!.Members.First().UserId;

        var result = account.InviteMemberByEmail(new Email("ana@example.com"), PermissionType.Editor, ownerUserId,
            notice: Notice, inviterEmail: "Ana@Example.com");

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.CannotInviteExistingMember);
        Assert.Empty(account.Invites);
        Assert.Empty(account.Events.OfType<AccountMemberInviteNoticeDomainEvent>());
    }

    [Fact]
    public async Task RespondInvite_EmailInviteWithMatchingLoginEmail_LinksAndAddsMember()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerUserId = account!.Members.First().UserId;
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, ownerUserId);
        var invite = account.Invites.Single();
        var bia = Guid.NewGuid();

        var result = account.RespondInvite(invite.Id, bia, "Bia@Example.com");

        Assert.True(result.IsSuccess);
        Assert.Equal(bia, invite.UserId!.Value.Value);
        Assert.True(invite.IsAccepted);
        Assert.Contains(account.Members, m => m.UserId == bia);
    }

    [Fact]
    public async Task RespondInvite_EmailInviteWithAnotherLoginEmail_FailsWithoutLinking()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerUserId = account!.Members.First().UserId;
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, ownerUserId);
        var invite = account.Invites.Single();

        var result = account.RespondInvite(invite.Id, Guid.NewGuid(), "someone@example.com");

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.UserNotInvited);
        Assert.Null(invite.UserId);
        Assert.True(invite.IsActive);
    }

    [Fact]
    public async Task RejectInvite_EmailInviteWithMatchingLoginEmail_DeactivatesIt()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var ownerUserId = account!.Members.First().UserId;
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, ownerUserId);
        var invite = account.Invites.Single();

        var result = account.RejectInvite(invite.Id, Guid.NewGuid(), "bia@example.com");

        Assert.True(result.IsSuccess);
        Assert.False(invite.IsActive);
        Assert.Single(account.Members);
    }
}
