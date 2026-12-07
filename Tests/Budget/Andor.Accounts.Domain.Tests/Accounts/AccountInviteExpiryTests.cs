using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>Epic #278: an expired invite frees its seat, cannot be accepted and does not block a new invite.</summary>
public class AccountInviteExpiryTests
{
    private static readonly DateTime Sent = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime AfterExpiry = Sent.AddDays(8);

    private static readonly InviteNotice Notice = new("Ana Souza", "AS", "ana@example.com", "https://app.example.com/invites",
        "https://app.example.com/convite");

    private static async Task<(Account Account, Guid Owner)> AccountAsync()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(cancellationToken: TestContext.Current.CancellationToken);
        return (account!, account!.Members.First().UserId);
    }

    [Fact]
    public async Task InviteByEmail_StoresOnlyTheTokenHash_AndTheEmailLinkCarriesTheToken()
    {
        var (account, owner) = await AccountAsync();
        account.ClearEvents();

        var result = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, owner, notice: Notice, utcNow: Sent);

        Assert.True(result.IsSuccess);
        var invite = account.Invites.Single();
        Assert.Equal(Sent, invite.CreatedAt);
        Assert.Equal(Sent.AddDays(7), invite.ExpiresAt);
        var notices = account.Events.OfType<AccountMemberInviteNoticeDomainEvent>().ToList();
        var email = Assert.Single(notices, n => n.Channels!.SequenceEqual([Account.EmailChannel]));
        var inApp = Assert.Single(notices, n => n.Channels!.SequenceEqual([Account.InAppChannel]));

        const string prefix = "https://app.example.com/convite?token=";
        Assert.StartsWith(prefix, email.Values["<accept_url>"]);
        var token = email.Values["<accept_url>"][prefix.Length..];
        Assert.Equal(Invite.HashToken(token), invite.TokenHash);

        // The In-app values are returned by the inbox API: the token never goes there.
        Assert.DoesNotContain(inApp.Values.Values, v => v.Contains(token, StringComparison.Ordinal));
        Assert.StartsWith($"https://app.example.com/invites?invite={invite.Id.Value:D}", inApp.Values["<accept_url>"]);
        Assert.EndsWith("answer=decline", email.Values["<decline_url>"]);
    }

    [Fact]
    public async Task InviteByUser_AlsoGetsAToken()
    {
        var (account, owner) = await AccountAsync();

        _ = account.InviteMemberByUser(UserId.New(), PermissionType.Viewer, owner, notice: Notice, utcNow: Sent);

        var invite = account.Invites.Single();
        Assert.NotNull(invite.TokenHash);
        Assert.Equal(Sent.AddDays(7), invite.ExpiresAt);
    }

    [Fact]
    public async Task ExpiredInvite_FreesItsSeat()
    {
        var (account, owner) = await AccountAsync();
        var limit = new LimitValue(2);
        _ = account.InviteMemberByEmail(new Email("a@example.com"), PermissionType.Editor, owner, limit, utcNow: Sent);

        Assert.Equal(2, account.MemberSeatCountAt(Sent.AddDays(1)));
        Assert.Equal(1, account.MemberSeatCountAt(AfterExpiry));

        var other = account.InviteMemberByEmail(new Email("b@example.com"), PermissionType.Editor, owner, limit, utcNow: AfterExpiry);
        Assert.True(other.IsSuccess);
    }

    [Fact]
    public async Task PendingInvite_StillTakesItsSeat()
    {
        var (account, owner) = await AccountAsync();
        var limit = new LimitValue(2);
        _ = account.InviteMemberByEmail(new Email("a@example.com"), PermissionType.Editor, owner, limit, utcNow: Sent);
        account.ResetNotifications();

        var other = account.InviteMemberByEmail(new Email("b@example.com"), PermissionType.Editor, owner, limit, utcNow: Sent.AddDays(6));

        Assert.Contains(other.Errors, e => e.Error == AccountErrorCode.PlanLimitReached);
    }

    [Fact]
    public async Task ExpiredInvite_DoesNotBlockANewInviteToTheSameAddress_AndIsRetired()
    {
        var (account, owner) = await AccountAsync();
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, owner, utcNow: Sent);
        var expired = account.Invites.Single();

        var again = account.InviteMemberByEmail(new Email("Bia@Example.com"), PermissionType.Viewer, owner, utcNow: AfterExpiry);

        Assert.True(again.IsSuccess);
        Assert.Equal(2, account.Invites.Count);
        Assert.False(expired.IsActive);
        Assert.Single(account.Invites, x => x.IsPending(AfterExpiry));
    }

    [Fact]
    public async Task PendingInvite_StillBlocksANewInviteToTheSameAddress()
    {
        var (account, owner) = await AccountAsync();
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, owner, utcNow: Sent);
        account.ResetNotifications();

        var again = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, owner, utcNow: Sent.AddDays(3));

        Assert.Contains(again.Errors, e => e.Error == AccountErrorCode.InviteAlreadyExists);
    }

    [Fact]
    public async Task ExpiredUserInvite_DoesNotBlockANewInviteToTheSameUser()
    {
        var (account, owner) = await AccountAsync();
        var invited = UserId.New();
        _ = account.InviteMemberByUser(invited, PermissionType.Editor, owner, utcNow: Sent);
        account.ResetNotifications();

        Assert.Contains(account.InviteMemberByUser(invited, PermissionType.Editor, owner, utcNow: Sent.AddDays(1)).Errors,
            e => e.Error == AccountErrorCode.InviteAlreadyExists);
        account.ResetNotifications();
        Assert.True(account.InviteMemberByUser(invited, PermissionType.Editor, owner, utcNow: AfterExpiry).IsSuccess);
    }

    [Fact]
    public async Task AcceptingAnExpiredInvite_FailsWithInviteExpired_WithoutLinkingTheUser()
    {
        var (account, owner) = await AccountAsync();
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, owner, utcNow: Sent);
        var invite = account.Invites.Single();

        var result = account.RespondInvite(invite.Id, Guid.NewGuid(), "bia@example.com", AfterExpiry);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.InviteExpired);
        Assert.Null(invite.UserId);
        Assert.False(invite.IsAccepted);
        Assert.Single(account.Members);
    }

    [Fact]
    public async Task AcceptingBeforeTheExpiry_Works()
    {
        var (account, owner) = await AccountAsync();
        _ = account.InviteMemberByEmail(new Email("bia@example.com"), PermissionType.Editor, owner, utcNow: Sent);
        var invite = account.Invites.Single();

        var result = account.RespondInvite(invite.Id, Guid.NewGuid(), "bia@example.com", Sent.AddDays(6));

        Assert.True(result.IsSuccess);
        Assert.True(invite.IsAccepted);
    }
}
