using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>Epic #278 "Reenviar": a new token and validity, the notice again with new keys, a history line.</summary>
public class AccountResendInviteTests
{
    private static readonly DateTime Sent = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime AfterExpiry = Sent.AddDays(8);

    private static readonly InviteNotice Notice = new("Ana Souza", "AS", "ana@example.com", "https://app.example.com/invites",
        "https://app.example.com/convite");

    private static async Task<(Account Account, Guid Owner, Invite Invite)> InvitedAsync(PermissionType? role = null)
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var owner = account!.Members.First().UserId;
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), role ?? PermissionType.Editor, owner, notice: Notice, utcNow: Sent);
        account.ClearEvents();
        return (account, owner, account.Invites.Single());
    }

    private static string TokenOf(AccountMemberInviteNoticeDomainEvent notice)
        => notice.Values["<accept_url>"]["https://app.example.com/convite?token=".Length..];

    [Fact]
    public async Task Resend_PendingInvite_IssuesANewTokenAndValidity_AndNoticesAgain()
    {
        var (account, owner, invite) = await InvitedAsync();
        var previousHash = invite.TokenHash;

        var result = account.ResendInvite(invite.Id, owner, notice: Notice, utcNow: Sent.AddDays(2));

        Assert.True(result.IsSuccess);
        Assert.NotEqual(previousHash, invite.TokenHash);
        Assert.Equal(Sent.AddDays(9), invite.ExpiresAt);
        Assert.Equal(Sent, invite.CreatedAt);

        var notices = account.Events.OfType<AccountMemberInviteNoticeDomainEvent>().ToList();
        Assert.Equal(2, notices.Count);
        var email = Assert.Single(notices, n => n.Channels!.Contains(Account.EmailChannel));
        Assert.Equal(Invite.HashToken(TokenOf(email)), invite.TokenHash);
        Assert.Equal($"account-invite:{invite.Id.Value:N}:{invite.ExpiresAt.Ticks}", email.IdempotencyKey);
        Assert.Contains(account.Events, e => e is AccountMemberInvitedDomainEvent);

        var line = Assert.Single(account.Events.OfType<AccountChangeDomainEvent>().Select(e => e.AccountHistory).OfType<AccountHistoryEntry>());
        Assert.Equal(AccountEventActions.InviteResent, line.Action);
        Assert.Equal("bia@example.com", line.Subject);
        Assert.Equal(invite.Id.Value, line.RefId);
    }

    [Fact]
    public async Task Resend_ExpiredInvite_MakesItPendingAgain()
    {
        var (account, owner, invite) = await InvitedAsync();

        var result = account.ResendInvite(invite.Id, owner, new LimitValue(2), Notice, AfterExpiry);

        Assert.True(result.IsSuccess);
        Assert.True(invite.IsPending(AfterExpiry));
        Assert.Equal(AfterExpiry.AddDays(7), invite.ExpiresAt);
    }

    [Fact]
    public async Task Resend_ExpiredInvite_NeedsAFreeSeatAgain()
    {
        var (account, owner, invite) = await InvitedAsync();
        _ = account.InviteMemberByEmail(new Email("carla@example.com"), PermissionType.Editor, owner, utcNow: Sent.AddDays(7));
        account.ResetNotifications();
        account.ClearEvents();

        var result = account.ResendInvite(invite.Id, owner, new LimitValue(2), Notice, AfterExpiry);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.PlanLimitReached);
        Assert.True(invite.IsExpired(AfterExpiry));
        Assert.Empty(account.Events);
    }

    [Fact]
    public async Task Resend_PendingInvite_DoesNotCheckTheSeatAgain()
    {
        var (account, owner, invite) = await InvitedAsync();

        var result = account.ResendInvite(invite.Id, owner, new LimitValue(1), Notice, Sent.AddDays(1));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Resend_ExpiredInvite_ReplacedByANewInvite_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var owner = account!.Members.First().UserId;
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Editor, owner, utcNow: Sent);
        var old = account.Invites.Single();
        // A new invite of the same user retires the expired one: only the new one can be resent.
        _ = account.InviteMemberByUser(invited, PermissionType.Editor, owner, utcNow: AfterExpiry);
        Assert.False(old.IsActive);

        var result = account.ResendInvite(old.Id, owner, utcNow: AfterExpiry);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteNotFound);
    }

    [Fact]
    public async Task Resend_UserInvite_RecordsTheUserAsTheTarget()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var owner = account!.Members.First().UserId;
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Viewer, owner, notice: Notice, utcNow: Sent);
        account.ClearEvents();
        var invite = account.Invites.Single();

        var result = account.ResendInvite(invite.Id, owner, notice: Notice, utcNow: AfterExpiry);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(account.Events.OfType<AccountChangeDomainEvent>().Select(e => e.AccountHistory).OfType<AccountHistoryEntry>());
        Assert.Equal("user", line.RefType);
        Assert.Equal(invited.Value, line.RefId);
    }

    [Fact]
    public async Task Resend_AnInviteOfSomeoneWhoBecameAMember_Fails()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        var owner = account!.Members.First().UserId;
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Viewer, owner, utcNow: Sent);
        _ = account.LinkMember(new User { Id = invited }, PermissionType.Viewer, owner);
        account.ResetNotifications();

        var result = account.ResendInvite(account.Invites.Single().Id, owner, utcNow: Sent.AddDays(1));

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.CannotInviteExistingMember);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Resend_AnAnsweredInvite_Fails(bool accept)
    {
        var (account, owner, invite) = await InvitedAsync();
        _ = accept
            ? account.RespondInvite(invite.Id, Guid.NewGuid(), "bia@example.com", Sent.AddDays(1))
            : account.RejectInvite(invite.Id, Guid.NewGuid(), "bia@example.com");

        var result = account.ResendInvite(invite.Id, owner, utcNow: Sent.AddDays(2));

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteNotFound);
    }

    [Fact]
    public async Task Resend_AnUnknownInvite_Fails()
    {
        var (account, owner, _) = await InvitedAsync();

        var result = account.ResendInvite(Andor.Accounts.Domain.Invites.ValueObjects.InviteId.New(), owner, utcNow: Sent);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteNotFound);
    }

    [Fact]
    public async Task Resend_ByANonMember_Fails()
    {
        var (account, _, invite) = await InvitedAsync();

        var result = account.ResendInvite(invite.Id, Guid.NewGuid(), utcNow: Sent.AddDays(1));

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.UserNotMember);
    }

    [Fact]
    public async Task Resend_AnOwnerInvite_ByAnEditor_Fails()
    {
        var (account, owner, invite) = await InvitedAsync(PermissionType.Owner);
        var editor = UserId.New();
        _ = account.LinkMember(new User { Id = editor }, PermissionType.Editor, owner);
        account.ResetNotifications();

        var result = account.ResendInvite(invite.Id, editor.Value, utcNow: Sent.AddDays(1));

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.OnlyOwnerCanInviteMembers);
    }
}
