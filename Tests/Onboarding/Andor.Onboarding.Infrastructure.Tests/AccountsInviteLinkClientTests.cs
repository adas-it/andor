using System.Net;
using System.Text;
using Andor.Onboarding.Application.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.Onboarding.Infrastructure.Tests;

/// <summary>How Onboarding reads Accounts' invite preview (Epic #278).</summary>
public class AccountsInviteLinkClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return await answer(request);
        }
    }

    private static (AccountsInviteLinkClient Client, StubHandler Handler) Client(HttpStatusCode status, string body)
        => Client(_ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));

    private static (AccountsInviteLinkClient Client, StubHandler Handler) Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer)
    {
        var handler = new StubHandler(answer);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://accounts.test/") };
        return (new AccountsInviteLinkClient(http, NullLogger<AccountsInviteLinkClient>.Instance), handler);
    }

    [Fact]
    public async Task Valid_ReadsTheInvite_AndPostsTheTokenInTheBody()
    {
        var inviteId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var (client, handler) = Client(HttpStatusCode.OK,
            $$"""{"data":{"inviteId":"{{inviteId}}","accountId":"{{accountId}}","accountName":"Casa","email":"bia@example.com"},"errors":[]}""");

        var link = await client.CheckAsync("the-token", CancellationToken.None);

        link.Should().Be(new InviteLink(InviteLinkStatus.Valid, inviteId, accountId, "bia@example.com"));
        handler.Request!.Method.Should().Be(HttpMethod.Post);
        handler.Request.RequestUri!.ToString().Should().Be("https://accounts.test/v1/invites/preview");
        handler.Request.RequestUri.Query.Should().BeEmpty();
        handler.Body.Should().Be("""{"token":"the-token"}""");
    }

    [Fact]
    public async Task Valid_InviteOfAUser_HasNoEmail()
    {
        var (client, _) = Client(HttpStatusCode.OK,
            $$"""{"data":{"inviteId":"{{Guid.NewGuid()}}","accountId":"{{Guid.NewGuid()}}","email":null} }""");

        (await client.CheckAsync("t", CancellationToken.None)).Email.Should().BeNull();
    }

    [Theory]
    [InlineData("""{"errors":[{"code":{"value":16108},"message":"x"}]}""", InviteLinkStatus.Invalid)]
    [InlineData("""{"errors":[{"code":{"value":16109},"message":"x"}]}""", InviteLinkStatus.Expired)]
    [InlineData("""{"errors":[{"code":16110,"message":"x"}]}""", InviteLinkStatus.Used)]
    [InlineData("""{"errors":[{"code":{"value":1},"message":"x"}]}""", InviteLinkStatus.Unavailable)]
    [InlineData("""{"errors":[{"message":"x"}]}""", InviteLinkStatus.Unavailable)]
    [InlineData("""{"errors":[{"code":"16108"}]}""", InviteLinkStatus.Unavailable)]
    [InlineData("""{}""", InviteLinkStatus.Unavailable)]
    public async Task Refused_MapsTheErrorCode(string body, InviteLinkStatus expected)
    {
        var (client, _) = Client(HttpStatusCode.BadRequest, body);

        (await client.CheckAsync("t", CancellationToken.None)).Status.Should().Be(expected);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task OtherStatuses_AreUnavailable(HttpStatusCode status)
    {
        var (client, _) = Client(status, "{}");

        (await client.CheckAsync("t", CancellationToken.None)).Status.Should().Be(InviteLinkStatus.Unavailable);
    }

    [Fact]
    public async Task NotJson_IsUnavailable()
    {
        var (client, _) = Client(HttpStatusCode.OK, "<html/>");

        (await client.CheckAsync("t", CancellationToken.None)).Status.Should().Be(InviteLinkStatus.Unavailable);
    }

    [Fact]
    public async Task NetworkFailure_IsUnavailable()
    {
        var (client, _) = Client(_ => throw new HttpRequestException("down"));

        (await client.CheckAsync("t", CancellationToken.None)).Status.Should().Be(InviteLinkStatus.Unavailable);
    }

    [Fact]
    public async Task Cancellation_ByTheCaller_IsNotSwallowed()
    {
        using var cancellation = new CancellationTokenSource();
        var (client, _) = Client(_ =>
        {
            cancellation.Cancel();
            throw new TaskCanceledException();
        });

        var act = () => client.CheckAsync("t", cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
