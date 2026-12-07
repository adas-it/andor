using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

/// <summary>A clock the tests move forward, to see invites expire.</summary>
public sealed class MovableClock : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);
}

/// <summary>One Accounts host per test class with its own clock.</summary>
public sealed class InviteLinkFixture : IDisposable
{
    public MovableClock Clock { get; } = new();

    public AccountsApiFactory Factory { get; }

    public InviteLinkFixture()
    {
        Factory = new AccountsApiFactory { TestServices = services => services.AddSingleton<TimeProvider>(Clock) };
    }

    public void Dispose() => Factory.Dispose();
}

/// <summary>
/// Epic #278 over HTTP: the token of the e-mail link, the anonymous preview, the 7-day validity in the inviter's list and
/// in the invitee's "mine", and "Reenviar".
/// </summary>
public sealed partial class InviteLinkTests(InviteLinkFixture fixture) : IClassFixture<InviteLinkFixture>
{
    private readonly AccountsApiFactory _factory = fixture.Factory;
    private static readonly CancellationToken Ct = CancellationToken.None;

    [GeneratedRegex("convite\\?token=([A-Za-z0-9_-]{43})")]
    private static partial Regex TokenLink();

    [Fact]
    public async Task Preview_WithTheEmailToken_ShowsTheInvite_WithoutLogin()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var email = NewEmail();
        var invite = await InviteAsync(owner, accountId, email, PermissionType.Editor);
        var token = await TokenOfAsync(invite.Id);

        using var anonymous = _factory.CreateClient();
        var response = await anonymous.PostAsJsonAsync("v1/invites/preview", new InvitePreviewInput(token), ComponentTestJson.Options, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var preview = (await response.Content.ReadFromJsonAsync<DefaultResponse<InvitePreviewOutput>>(ComponentTestJson.Options, Ct))!.Data!;
        preview.InviteId.Should().Be(Guid.Parse(invite.Id));
        preview.AccountId.Should().Be(accountId);
        preview.AccountName.Should().Be("Invite Link Account");
        preview.Email.Should().Be(email);
        preview.PermissionKey.Should().Be(PermissionType.Editor.Key);
        preview.PermissionName.Should().Be(PermissionType.Editor.Name);
        preview.InviterName.Should().Be("Olivia Owner");
        preview.ExpiresAt.Should().Be(invite.ExpiresAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public async Task Preview_WithAnUnknownToken_Fails16113(string? token)
        => (await PreviewErrorAsync(token)).Should().Be(16113);

    [Fact]
    public async Task Preview_WithAnOverlongToken_Fails16113()
        => (await PreviewErrorAsync(new string('a', 500))).Should().Be(16113);

    [Fact]
    public async Task Preview_OfACancelledInvite_Fails16113()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var invite = await InviteAsync(owner, accountId, NewEmail(), PermissionType.Viewer);
        var token = await TokenOfAsync(invite.Id);
        (await owner.DeleteAsync($"v1/account/{accountId}/invites/{invite.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PreviewErrorAsync(token)).Should().Be(16113);
    }

    [Fact]
    public async Task Preview_OfAnAcceptedInvite_Fails16115()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var email = NewEmail();
        var invite = await InviteAsync(owner, accountId, email, PermissionType.Viewer);
        var token = await TokenOfAsync(invite.Id);
        using var invitee = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Group"));
        invitee.SetTestEmail(email);
        (await invitee.PostAsJsonAsync($"v1/account/{accountId}/invites/{invite.Id}/answer", new AnswerInviteInput(true),
            ComponentTestJson.Options, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PreviewErrorAsync(token)).Should().Be(16115);
    }

    [Fact]
    public async Task ExpiredInvite_IsShownExpired_LeavesMine_CannotBeAccepted_AndIsResentWithANewLink()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var email = NewEmail();
        var invite = await InviteAsync(owner, accountId, email, PermissionType.Editor);
        invite.Status.Should().Be("pending");
        invite.ExpiresAt.Should().BeCloseTo(invite.CreatedAt.AddDays(7), TimeSpan.FromSeconds(1));
        var oldToken = await TokenOfAsync(invite.Id);
        using var invitee = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Group"));
        invitee.SetTestEmail(email);
        (await MineAsync(invitee)).Should().Contain(i => i.Id == Guid.Parse(invite.Id));

        fixture.Clock.Advance(TimeSpan.FromDays(8));
        try
        {
            (await ListAsync(owner, accountId)).Single(i => i.Id == invite.Id).Status.Should().Be("expired");
            (await MineAsync(invitee)).Should().NotContain(i => i.Id == Guid.Parse(invite.Id));
            (await PreviewErrorAsync(oldToken)).Should().Be(16114);

            var answer = await invitee.PostAsJsonAsync($"v1/account/{accountId}/invites/{invite.Id}/answer", new AnswerInviteInput(true),
                ComponentTestJson.Options, Ct);
            answer.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await answer.Content.ReadAsStringAsync(Ct)).Should().Contain("16112");

            var resend = await owner.PostAsync($"v1/account/{accountId}/invites/{invite.Id}/resend", null, Ct);
            resend.StatusCode.Should().Be(HttpStatusCode.OK);
            var resent = (await resend.Content.ReadFromJsonAsync<DefaultResponse<InviteOutput>>(ComponentTestJson.Options, Ct))!.Data!;
            resent.Status.Should().Be("pending");
            resent.ExpiresAt.Should().BeAfter(invite.ExpiresAt.AddDays(7));

            var newToken = await TokenOfAsync(invite.Id);
            newToken.Should().NotBe(oldToken);
            (await PreviewErrorAsync(oldToken)).Should().Be(16113);
            (await PreviewErrorAsync(newToken)).Should().Be(0);
            (await MineAsync(invitee)).Should().Contain(i => i.Id == Guid.Parse(invite.Id));
        }
        finally
        {
            fixture.Clock.Advance(TimeSpan.FromDays(-8));
        }
    }

    [Fact]
    public async Task Resend_OfAnUnknownInvite_Fails16116()
    {
        var (accountId, owner) = await CreateAccountAsync();

        var response = await owner.PostAsync($"v1/account/{accountId}/invites/{Guid.NewGuid()}/resend", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("16116");
    }

    [Fact]
    public async Task Answer_ByAnotherEmail_Fails16117()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var invite = await InviteAsync(owner, accountId, NewEmail(), PermissionType.Editor);
        using var other = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Group"));
        other.SetTestEmail(NewEmail());

        var answer = await other.PostAsJsonAsync($"v1/account/{accountId}/invites/{invite.Id}/answer", new AnswerInviteInput(true),
            ComponentTestJson.Options, Ct);

        answer.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await answer.Content.ReadAsStringAsync(Ct)).Should().Contain("16117");
    }

    [Fact]
    public async Task Resend_ByAViewer_IsForbidden()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var viewer = new TestUser(Guid.NewGuid(), "Group");
        var viewerEmail = NewEmail();
        var invite = await InviteAsync(owner, accountId, viewerEmail, PermissionType.Viewer);
        using var viewerClient = _factory.CreateAuthenticatedClient(viewer);
        viewerClient.SetTestEmail(viewerEmail);
        await viewerClient.PostAsJsonAsync($"v1/account/{accountId}/invites/{invite.Id}/answer", new AnswerInviteInput(true),
            ComponentTestJson.Options, Ct);
        var other = await InviteAsync(owner, accountId, NewEmail(), PermissionType.Viewer);

        var response = await viewerClient.PostAsync($"v1/account/{accountId}/invites/{other.Id}/resend", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task InAppNotice_NeverCarriesTheToken()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var invite = await InviteAsync(owner, accountId, NewEmail(), PermissionType.Viewer);
        var token = await TokenOfAsync(invite.Id);

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var notices = await context.Set<OutboxMessage>().AsNoTracking()
            .Where(x => x.Type.Contains(nameof(AccountMemberInviteNoticeDomainEvent)) && x.Content.Contains(invite.Id))
            .ToListAsync(Ct);

        notices.Should().HaveCount(2);
        notices.Should().ContainSingle(x => x.Content.Contains(token));
        notices.Single(x => !x.Content.Contains(token)).Content.Should().Contain("in_app");
    }

    private async Task<int> PreviewErrorAsync(string? token)
    {
        using var anonymous = _factory.CreateClient();
        var response = await anonymous.PostAsJsonAsync("v1/invites/preview", new InvitePreviewInput(token), ComponentTestJson.Options, Ct);
        if (response.StatusCode == HttpStatusCode.OK)
        {
            return 0;
        }

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return body.RootElement.GetProperty("errors").EnumerateArray().Single().GetProperty("code").GetProperty("value").GetInt32();
    }

    private async Task<string> TokenOfAsync(string inviteId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var contents = await context.Set<OutboxMessage>().AsNoTracking()
            .Where(x => x.Type.Contains(nameof(AccountMemberInviteNoticeDomainEvent)) && x.Content.Contains(inviteId))
            .OrderByDescending(x => x.OccurredOn)
            .Select(x => x.Content)
            .ToListAsync(Ct);
        return contents.Select(c => TokenLink().Match(c)).First(m => m.Success).Groups[1].Value;
    }

    private static string NewEmail() => $"guest-{Guid.NewGuid():N}@example.com";

    private static async Task<List<InviteOutput>> ListAsync(HttpClient owner, Guid accountId)
        => (await (await owner.GetAsync($"v1/account/{accountId}/invites", Ct)).Content
            .ReadFromJsonAsync<DefaultResponse<ListInviteOutput>>(ComponentTestJson.Options, Ct))!.Data!.Items;

    private static async Task<List<MyInviteOutput>> MineAsync(HttpClient invitee)
        => (await (await invitee.GetAsync("v1/invites/mine", Ct)).Content
            .ReadFromJsonAsync<DefaultResponse<List<MyInviteOutput>>>(ComponentTestJson.Options, Ct))!.Data!;

    private static async Task<InviteOutput> InviteAsync(HttpClient owner, Guid accountId, string email, PermissionType role)
    {
        var response = await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput(email, null, role.Key),
            ComponentTestJson.Options, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await ListAsync(owner, accountId)).Single(i => i.Email == email);
    }

    private async Task<(Guid AccountId, HttpClient Owner)> CreateAccountAsync()
    {
        Guid currencyId;
        using (var scope = _factory.Services.CreateScope())
        {
            currencyId = (await scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>().GetByIsoAsync("BRL", Ct))!.Id;
        }

        var ownerId = Guid.NewGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMemberProfileRepository>().UpsertAsync(ownerId, "Olivia", "Owner", Ct);
        }

        var owner = _factory.CreateAuthenticatedClient(new TestUser(ownerId, "Group"));
        var response = await owner.PostAsJsonAsync("v1/Account", new AccountInput("Invite Link Account", currencyId.ToString()),
            ComponentTestJson.Options, Ct);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, Ct);
        return (Guid.Parse(body!.Data!.Id), owner);
    }
}

/// <summary>The preview is limited per client IP: its own host, so the other tests keep their window.</summary>
public sealed class InvitePreviewRateLimitTests : IDisposable
{
    private readonly AccountsApiFactory _factory = new();

    [Fact]
    public async Task Preview_BeyondTheLimit_Answers429()
    {
        using var anonymous = _factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i <= Andor.Accounts.RestApi.InviteRateLimits.PermitLimit; i++)
        {
            var response = await anonymous.PostAsJsonAsync("v1/invites/preview", new InvitePreviewInput("x"), ComponentTestJson.Options,
                CancellationToken.None);
            statuses.Add(response.StatusCode);
        }

        statuses.Take(Andor.Accounts.RestApi.InviteRateLimits.PermitLimit).Should().AllSatisfy(s => s.Should().Be(HttpStatusCode.BadRequest));
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public void TestSupport_LiftsTheLimit()
    {
        using var lease = Andor.Accounts.RestApi.InviteRateLimits.IpPartition("1.2.3.4", testSupport: true).Factory("x").AttemptAcquire();
        lease.IsAcquired.Should().BeTrue();
    }

    public void Dispose() => _factory.Dispose();
}
