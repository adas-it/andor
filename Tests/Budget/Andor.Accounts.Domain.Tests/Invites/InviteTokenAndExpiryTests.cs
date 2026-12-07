using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Invites;

/// <summary>Epic #278: the invite link's token (only its SHA-256 is kept) and the 7-day validity.</summary>
public class InviteTokenAndExpiryTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private static Invite NewInvite(DateTime? createdAt = null)
    {
        var (result, invite) = Invite.NewForEmail(AccountId.New(), new Email("guest@example.com"), PermissionType.Editor, createdAt ?? Now);
        Assert.True(result.IsSuccess);
        return invite!;
    }

    [Fact]
    public void NewInvite_ExpiresSevenDaysAfterItWasCreated_WithoutAToken()
    {
        var invite = NewInvite();

        Assert.Equal(Now, invite.CreatedAt);
        Assert.Equal(Now.AddDays(7), invite.ExpiresAt);
        Assert.Null(invite.TokenHash);
    }

    [Fact]
    public void NewUserInvite_AlsoGetsTheValidity()
    {
        var (_, invite) = Invite.NewForUser(AccountId.New(), UserId.New(), PermissionType.Viewer, Now);

        Assert.Equal(Now.AddDays(7), invite!.ExpiresAt);
    }

    [Fact]
    public void IssueToken_Returns32RandomBytesInBase64Url_AndKeepsOnlyTheirHash()
    {
        var invite = NewInvite();

        var token = invite.IssueToken(Now);

        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.Equal(Invite.HashToken(token), invite.TokenHash);
        Assert.Matches("^[0-9a-f]{64}$", invite.TokenHash!);
        Assert.DoesNotContain(token, invite.TokenHash!, StringComparison.Ordinal);
    }

    [Fact]
    public void IssueToken_Again_ReplacesTheTokenAndStartsANewPeriod()
    {
        var invite = NewInvite();
        var first = invite.IssueToken(Now);

        var second = invite.IssueToken(Now.AddDays(10));

        Assert.NotEqual(first, second);
        Assert.Equal(Invite.HashToken(second), invite.TokenHash);
        Assert.NotEqual(Invite.HashToken(first), invite.TokenHash);
        Assert.Equal(Now.AddDays(17), invite.ExpiresAt);
        Assert.Equal(Now, invite.CreatedAt);
    }

    [Fact]
    public void HashToken_IsTheLowercaseHexSha256OfTheUtf8Token()
        => Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Invite.HashToken("abc"));

    [Fact]
    public void Invite_IsPendingUntilItExpires()
    {
        var invite = NewInvite();

        Assert.True(invite.IsPending(Now.AddDays(7).AddTicks(-1)));
        Assert.False(invite.IsExpired(Now.AddDays(7).AddTicks(-1)));
        Assert.False(invite.IsPending(Now.AddDays(7)));
        Assert.True(invite.IsExpired(Now.AddDays(7)));
        Assert.True(invite.IsOpen);
    }

    [Fact]
    public void StatusAt_TellsPendingExpiredAcceptedAndInactive()
    {
        var pending = NewInvite();
        Assert.Equal(InviteStatuses.Pending, pending.StatusAt(Now));
        Assert.Equal(InviteStatuses.Expired, pending.StatusAt(Now.AddDays(8)));

        var accepted = NewInvite();
        _ = accepted.LinkUser(UserId.New());
        _ = accepted.Accept();
        Assert.Equal(InviteStatuses.Accepted, accepted.StatusAt(Now.AddDays(8)));
        Assert.False(accepted.IsOpen);

        var declined = NewInvite();
        _ = declined.Reject();
        Assert.Equal(InviteStatuses.Inactive, declined.StatusAt(Now));
        Assert.False(declined.IsPending(Now));
    }
}
