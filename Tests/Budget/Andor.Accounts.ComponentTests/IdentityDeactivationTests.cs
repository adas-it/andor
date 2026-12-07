using System.Net;
using Andor.Accounts.Service;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.Accounts.ComponentTests;

/// <summary>The call to Identity that turns the caller's sign-in off.</summary>
public sealed class IdentityDeactivationTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }

    private static IdentityDeactivation Client(Func<HttpRequestMessage, HttpResponseMessage> answer)
        => new(new HttpClient(new Handler(answer)) { BaseAddress = IdentityDeactivation.BaseAddress("https://id.example.test/identity") },
            NullLogger<IdentityDeactivation>.Instance);

    [Theory]
    [InlineData(HttpStatusCode.NoContent, true)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    public async Task SendsTheCallersTokenAndReportsTheAnswer(HttpStatusCode status, bool expected)
    {
        HttpRequestMessage? sent = null;
        var client = Client(request =>
        {
            sent = request;
            return new HttpResponseMessage(status);
        });

        var done = await client.DeactivateAsync("token", TestContext.Current.CancellationToken);

        done.Should().Be(expected);
        sent!.RequestUri.Should().Be("https://id.example.test/identity/api/account/deactivate");
        sent.Headers.Authorization!.Parameter.Should().Be("token");
    }

    [Fact]
    public async Task AnUnreachableIdentity_IsARefusal()
    {
        var client = Client(_ => throw new HttpRequestException("down"));

        (await client.DeactivateAsync("token", TestContext.Current.CancellationToken)).Should().BeFalse();
        IdentityDeactivation.BaseAddress(null).Should().BeNull();
    }
}
