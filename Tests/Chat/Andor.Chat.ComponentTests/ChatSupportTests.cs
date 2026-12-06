using System.Text;
using Andor.Chat.Application;
using Andor.Chat.Binder;
using Andor.Chat.Infrastructure;
using Andor.Chat.RestApi;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Andor.Chat.ComponentTests;

/// <summary>The small pieces around the chat: rate limiter window, hub token reading, wiring and design-time context.</summary>
public sealed class ChatSupportTests
{
    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Rate_limiter_frees_the_user_after_the_minute_and_keeps_users_apart()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        var limiter = new ChatRateLimiter(clock);
        var user = Guid.NewGuid();

        for (var i = 0; i < ChatRateLimiter.PerMinute; i++)
        {
            limiter.TryTake(user).Should().BeTrue();
        }

        limiter.TryTake(user).Should().BeFalse();
        limiter.TryTake(Guid.NewGuid()).Should().BeTrue();

        clock.Now = clock.Now.AddSeconds(61);
        limiter.TryTake(user).Should().BeTrue();
    }

    [Theory]
    [InlineData("Bearer abc.def", "?x=1", "abc.def")]
    [InlineData("bearer lower", "", "lower")]
    [InlineData("", "?access_token=from-query", "from-query")]
    [InlineData("Basic Zm9v", "?access_token=from-query", "from-query")]
    [InlineData("Bearer ", "", null)]
    [InlineData("", "", null)]
    public void Bearer_token_comes_from_the_header_or_the_query_string(string header, string query, string? expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = header;
        context.Request.QueryString = new QueryString(query);

        ChatHub.BearerTokenOf(context.Request).Should().Be(expected);
    }

    [Fact]
    public void Bearer_token_of_no_request_is_null()
        => ChatHub.BearerTokenOf(null).Should().BeNull();

    [Fact]
    public void Design_time_factory_builds_a_context_of_the_chat_schema()
    {
        using var context = new ChatContextFactory().CreateDbContext([]);

        context.Model.FindEntityType(typeof(Andor.Chat.Domain.ChatMessage)).Should().NotBeNull();
        context.Model.FindEntityType(typeof(Andor.Chat.Domain.ChatMessage))!.GetSchema().Should().Be(ChatContext.Schema);
    }

    [Fact]
    public async Task Hub_token_in_the_query_string_becomes_the_authorization_header_only_on_the_hub_path()
    {
        string? seenOnHub = null;
        string? seenElsewhere = null;
        var terminal = new ApplicationBuilder(new ServiceCollection().BuildServiceProvider());
        terminal.UseChatHubToken();
        terminal.Run(context =>
        {
            var header = context.Request.Headers.Authorization.ToString();
            if (context.Request.Path.StartsWithSegments(ChatHub.Path))
            {
                seenOnHub = header;
            }
            else
            {
                seenElsewhere = header;
            }

            return Task.CompletedTask;
        });
        var handler = terminal.Build();

        var hub = new DefaultHttpContext();
        hub.Request.Path = ChatHub.Path;
        hub.Request.QueryString = new QueryString("?access_token=tok");
        await handler(hub);
        var other = new DefaultHttpContext();
        other.Request.Path = "/v1/other";
        other.Request.QueryString = new QueryString("?access_token=tok");
        await handler(other);

        seenOnHub.Should().Be("Bearer tok");
        seenElsewhere.Should().BeEmpty();
    }

    [Fact]
    public void Azure_SignalR_mode_keeps_the_user_token_as_a_claim_of_the_connection()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration[ChatExtensions.AzureSignalRKey] = "Endpoint=https://signalr.invalid;AccessKey=" + Convert.ToBase64String(Encoding.UTF8.GetBytes("fake-key-for-tests")) + ";Version=1.0;";
        builder.UseChat(builder.Configuration);
        using var provider = builder.Services.BuildServiceProvider();
        var claims = provider.GetRequiredService<IOptions<ServiceOptions>>().Value.ClaimsProvider!;

        var withToken = new DefaultHttpContext();
        withToken.Request.Headers.Authorization = "Bearer user-jwt";
        var without = new DefaultHttpContext();

        claims(withToken).Should().ContainSingle(c => c.Type == ChatHub.UserTokenClaim).Which.Value.Should().Be("user-jwt");
        claims(without).Should().NotContain(c => c.Type == ChatHub.UserTokenClaim);
    }

    [Fact]
    public void Outbox_provider_opens_one_context_for_the_chat()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Chat"] = "Server=fake.invalid;Database=fake" })
            .Build();
        var type = typeof(ChatExtensions).Assembly.GetType("Andor.Chat.Binder.ChatOutboxContextProvider")!;
        var provider = (IOutboxContextProvider)Activator.CreateInstance(type, configuration)!;

        var contexts = provider.CreateContexts();

        using var context = contexts.Should().ContainSingle().Subject;
        context.Should().BeOfType<ChatContext>();
    }
}
