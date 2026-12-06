using System.Net;
using System.Net.Http.Json;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Andor.ComponentTests.Common;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Chat.ComponentTests;

/// <summary>Spec chat-conta §2.3 (component): REST of the "Geral" and of the topics, system messages, unread, hub.</summary>
public sealed class ChatApiTests : IAsyncLifetime
{
    private static readonly TestUser Lucas = new(Guid.Parse("10000000-0000-0000-0000-000000000001"), "Users");
    private static readonly TestUser Ana = new(Guid.Parse("10000000-0000-0000-0000-000000000002"), "Users");
    private static readonly TestUser Bia = new(Guid.Parse("10000000-0000-0000-0000-000000000003"), "Users");
    private static readonly TestUser Stranger = new(Guid.Parse("10000000-0000-0000-0000-000000000009"), "Users");

    private readonly ChatApiFactory _factory = new();
    private readonly Guid _account = Guid.NewGuid();

    public ValueTask InitializeAsync()
    {
        _factory.Accounts.Member(_account, Lucas, "Lucas Silva");
        _factory.Accounts.Member(_account, Ana, "Ana Souza");
        _factory.Accounts.Member(_account, Bia, "Bia Lima", canView: true, canWrite: false);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Non_member_gets_403_on_every_endpoint()
    {
        var client = _factory.CreateAuthenticatedClient(Stranger);
        var topic = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"v1/account/{_account}/messages", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostMessageAsync(_account, "oi")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"v1/account/{_account}/topics", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"v1/account/{_account}/topics/{topic}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"v1/account/{_account}/topics/{topic}/resolve", null, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"v1/account/{_account}/unread", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"v1/account/{_account}/movement-picker", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Member_posts_in_general_and_reads_it_back_oldest_first()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        await (await lucas.PostMessageAsync(_account, "primeira")).DataAsync<ChatMessageOutput>();
        var second = await (await lucas.PostMessageAsync(_account, "  segunda  ")).DataAsync<ChatMessageOutput>();

        Assert.Equal("segunda", second.Text);
        Assert.Equal("Lucas Silva", second.Author!.Name);

        var page = await (await lucas.GetAsync($"v1/account/{_account}/messages?take=1", TestContext.Current.CancellationToken)).DataAsync<ChatMessagesOutput>();
        Assert.True(page.HasMore);
        Assert.Equal("segunda", Assert.Single(page.Items).Text);

        var older = await (await lucas.GetAsync($"v1/account/{_account}/messages?before={second.Id}", TestContext.Current.CancellationToken)).DataAsync<ChatMessagesOutput>();
        Assert.Equal("primeira", Assert.Single(older.Items).Text);
    }

    [Fact]
    public async Task Viewer_without_write_reads_but_cannot_post()
    {
        _factory.Accounts.Member(_account, Bia, "Bia Lima", canView: true, canWrite: false);
        var bia = _factory.CreateAuthenticatedClient(Bia);

        Assert.Equal(HttpStatusCode.OK, (await bia.GetAsync($"v1/account/{_account}/messages", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bia.PostMessageAsync(_account, "oi")).StatusCode);
    }

    [Fact]
    public async Task Message_with_movement_opens_topic_then_reuses_it_while_open()
    {
        var movement = _factory.Accounts.Movement(_account, "Jantar Tasca do Zé", Ana.Id);
        var lucas = _factory.CreateAuthenticatedClient(Lucas);

        var opening = await (await lucas.PostMessageAsync(_account, "Ana, foi o jantar de sábado?", movement)).DataAsync<ChatMessageOutput>();
        Assert.Null(opening.TopicId);
        Assert.NotNull(opening.Topic);
        Assert.Equal("open", opening.Topic!.Status);
        Assert.Equal("Jantar Tasca do Zé", opening.Movement!.Name);

        var again = await (await lucas.PostMessageAsync(_account, "e a gorjeta?", movement)).DataAsync<ChatMessageOutput>();
        Assert.Equal(opening.Topic.Id, again.TopicId);

        var topic = await (await lucas.GetAsync($"v1/account/{_account}/topics/{opening.Topic.Id}", TestContext.Current.CancellationToken)).DataAsync<ChatTopicOutput>();
        Assert.Equal(["Ana, foi o jantar de sábado?", "e a gorjeta?"], topic.Messages.Select(m => m.Text));

        // the creator of the movement is told (app + e-mail), without the message text
        var notice = Assert.Single(await _factory.NotificationsAsync(), n => n.Type == ChatNotificationTypes.TopicOpened);
        Assert.Equal(Ana.Id, notice.UserId);
        Assert.Contains("email", notice.Channels);
        Assert.DoesNotContain(notice.Values.Values, v => v.Contains("jantar de sábado"));
    }

    [Fact]
    public async Task Deleted_or_unknown_movement_cannot_be_linked()
    {
        var gone = _factory.Accounts.Movement(_account, "Uber", Ana.Id, deleted: true);
        var lucas = _factory.CreateAuthenticatedClient(Lucas);

        Assert.Equal(ChatErrors.MovementNotFound, await (await lucas.PostMessageAsync(_account, "?", gone)).ErrorAsync());
        Assert.Equal(ChatErrors.MovementNotFound, await (await lucas.PostMessageAsync(_account, "?", Guid.NewGuid())).ErrorAsync());
    }

    [Fact]
    public async Task Resolve_and_reopen_write_lines_and_a_new_message_after_resolving_opens_a_new_topic()
    {
        var movement = _factory.Accounts.Movement(_account, "Mercado", Lucas.Id);
        var ana = _factory.CreateAuthenticatedClient(Ana);
        var opening = await (await ana.PostMessageAsync(_account, "Esse mercado foi grande", movement)).DataAsync<ChatMessageOutput>();
        var topicId = opening.Topic!.Id;

        var resolved = await (await ana.PostAsync($"v1/account/{_account}/topics/{topicId}/resolve", null, TestContext.Current.CancellationToken)).DataAsync<ChatTopicRefOutput>();
        Assert.Equal("resolved", resolved.Status);
        Assert.Equal(17_010, await (await ana.PostAsync($"v1/account/{_account}/topics/{topicId}/resolve", null, TestContext.Current.CancellationToken)).ErrorAsync());

        var topic = await (await ana.GetAsync($"v1/account/{_account}/topics/{topicId}", TestContext.Current.CancellationToken)).DataAsync<ChatTopicOutput>();
        var line = topic.Messages.Last();
        Assert.Equal("system", line.Kind);
        Assert.Equal("resolved", line.System!.Action);
        Assert.Equal("Ana Souza", topic.ResolvedBy!.Name);

        var next = await (await ana.PostMessageAsync(_account, "outra dúvida", movement)).DataAsync<ChatMessageOutput>();
        Assert.NotEqual(topicId, next.Topic!.Id);

        var reopened = await (await ana.PostAsync($"v1/account/{_account}/topics/{topicId}/reopen", null, TestContext.Current.CancellationToken)).DataAsync<ChatTopicRefOutput>();
        Assert.Equal("open", reopened.Status);
    }

    [Fact]
    public async Task Replying_in_a_resolved_topic_reopens_it_and_notifies_participants()
    {
        var movement = _factory.Accounts.Movement(_account, "Farmácia", Lucas.Id);
        var ana = _factory.CreateAuthenticatedClient(Ana);
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var topicId = (await (await ana.PostMessageAsync(_account, "remédio?", movement)).DataAsync<ChatMessageOutput>()).Topic!.Id;
        await (await lucas.PostAsync($"v1/account/{_account}/topics/{topicId}/resolve", null, TestContext.Current.CancellationToken)).DataAsync<ChatTopicRefOutput>();

        var reply = await (await lucas.PostAsJsonAsync($"v1/account/{_account}/topics/{topicId}/messages", new PostMessageInput("sim, da Bia"), TestContext.Current.CancellationToken))
            .DataAsync<ChatMessageOutput>();
        Assert.Equal(topicId, reply.TopicId);

        var list = await (await ana.GetAsync($"v1/account/{_account}/topics?status=open", TestContext.Current.CancellationToken)).DataAsync<List<ChatTopicListItemOutput>>();
        var item = Assert.Single(list);
        Assert.Equal("Lucas: sim, da Bia", item.Preview);
        Assert.Equal(1, item.ReplyCount);

        Assert.Contains(await _factory.NotificationsAsync(), n => n.Type == ChatNotificationTypes.TopicReply && n.UserId == Ana.Id);
    }

    [Fact]
    public async Task Author_edits_within_15_minutes_and_deletes_others_cannot()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var ana = _factory.CreateAuthenticatedClient(Ana);
        var message = await (await lucas.PostMessageAsync(_account, "errado")).DataAsync<ChatMessageOutput>();

        Assert.Equal(17_004, await (await ana.PatchAsJsonAsync($"v1/account/{_account}/messages/{message.Id}", new EditMessageInput("x"), TestContext.Current.CancellationToken)).ErrorAsync());

        var edited = await (await lucas.PatchAsJsonAsync($"v1/account/{_account}/messages/{message.Id}", new EditMessageInput("certo"), TestContext.Current.CancellationToken))
            .DataAsync<ChatMessageOutput>();
        Assert.Equal("certo", edited.Text);
        Assert.NotNull(edited.EditedAt);

        var deleted = await (await lucas.DeleteAsync($"v1/account/{_account}/messages/{message.Id}", TestContext.Current.CancellationToken)).DataAsync<ChatMessageOutput>();
        Assert.True(deleted.Deleted);
        Assert.Equal(string.Empty, deleted.Text);
    }

    [Fact]
    public async Task Empty_or_too_long_text_is_refused()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        Assert.Equal(17_002, await (await lucas.PostMessageAsync(_account, "   ")).ErrorAsync());
        Assert.Equal(17_003, await (await lucas.PostMessageAsync(_account, new string('a', 2001))).ErrorAsync());
    }

    [Fact]
    public async Task System_message_only_when_editor_is_not_creator_and_groups_within_5_minutes()
    {
        var movement = _factory.Accounts.Movement(_account, "Jantar", Lucas.Id);
        await HandleAsync(new MovementChangedByOtherMessage
        {
            Id = _account, UserId = Lucas.Id, CreatorUserId = Lucas.Id, MovementId = movement, MovementName = "Jantar",
            Changes = [new ChatChangeOutput("category", "Alimentação", "Lazer")],
        });
        await HandleAsync(new MovementChangedByOtherMessage
        {
            Id = _account, UserId = Ana.Id, CreatorUserId = Lucas.Id, MovementId = movement, MovementName = "Jantar",
            Changes = [new ChatChangeOutput("category", "Alimentação", "Lazer")],
        });
        await HandleAsync(new MovementChangedByOtherMessage
        {
            Id = _account, UserId = Ana.Id, CreatorUserId = Lucas.Id, MovementId = movement, MovementName = "Jantar",
            Changes = [new ChatChangeOutput("value", "100", "120,50"), new ChatChangeOutput("category", "Lazer", "Restaurantes")],
        });

        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var page = await (await lucas.GetAsync($"v1/account/{_account}/messages", TestContext.Current.CancellationToken)).DataAsync<ChatMessagesOutput>();
        var line = Assert.Single(page.Items);
        Assert.Equal("system", line.Kind);
        Assert.Equal("Ana Souza", line.System!.Editor!.Name);
        var category = Assert.Single(line.System.Changes, c => c.Field == "category");
        Assert.Equal(("Alimentação", "Restaurantes"), (category.From, category.To));
        Assert.Contains(line.System.Changes, c => c.Field == "value");

        // system messages cannot be edited or deleted
        Assert.Equal(17_006, await (await lucas.DeleteAsync($"v1/account/{_account}/messages/{line.Id}", TestContext.Current.CancellationToken)).ErrorAsync());
    }

    [Fact]
    public async Task Unread_counts_others_messages_until_read()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var ana = _factory.CreateAuthenticatedClient(Ana);
        var movement = _factory.Accounts.Movement(_account, "Luz", Lucas.Id);

        await (await ana.PostMessageAsync(_account, "oi")).DataAsync<ChatMessageOutput>();
        var last = await (await ana.PostMessageAsync(_account, "tudo bem?")).DataAsync<ChatMessageOutput>();
        var opening = await (await ana.PostMessageAsync(_account, "a luz veio alta", movement)).DataAsync<ChatMessageOutput>();
        await (await ana.PostAsJsonAsync($"v1/account/{_account}/topics/{opening.Topic!.Id}/messages", new PostMessageInput("muito"), TestContext.Current.CancellationToken))
            .DataAsync<ChatMessageOutput>();

        var unread = await (await lucas.GetAsync($"v1/account/{_account}/unread", TestContext.Current.CancellationToken)).DataAsync<ChatUnreadOutput>();
        Assert.Equal(new ChatUnreadOutput(3, 1, 4), unread);
        Assert.Equal(0, (await (await ana.GetAsync($"v1/account/{_account}/unread", TestContext.Current.CancellationToken)).DataAsync<ChatUnreadOutput>()).Total);

        var afterRead = await (await lucas.PostAsJsonAsync($"v1/account/{_account}/read", new ReadInput(null, Guid.Parse(last.Id)), TestContext.Current.CancellationToken))
            .DataAsync<ChatUnreadOutput>();
        Assert.Equal(new ChatUnreadOutput(1, 1, 2), afterRead);
    }

    [Fact]
    public async Task Picker_passes_accounts_movements_through()
    {
        _factory.Accounts.Movement(_account, "Padaria", Lucas.Id);
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var response = await lucas.GetAsync($"v1/account/{_account}/movement-picker?q=pad", TestContext.Current.CancellationToken);
        Assert.Contains("Padaria", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Hub_joins_only_member_accounts_and_broadcasts_to_the_group()
    {
        await using var anaHub = _factory.Hub(Ana);
        await using var strangerHub = _factory.Hub(Stranger);
        var received = new TaskCompletionSource<ChatMessageOutput>(TaskCreationOptions.RunContinuationsAsynchronously);
        var strangerGot = false;
        anaHub.On<Guid, ChatMessageOutput>("messageCreated", (_, message) => received.TrySetResult(message));
        strangerHub.On<Guid, ChatMessageOutput>("messageCreated", (_, _) => strangerGot = true);
        await anaHub.StartAsync(TestContext.Current.CancellationToken);
        await strangerHub.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(await anaHub.InvokeAsync<bool>("JoinAccount", _account, TestContext.Current.CancellationToken));
        Assert.False(await strangerHub.InvokeAsync<bool>("JoinAccount", _account, TestContext.Current.CancellationToken));

        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        await (await lucas.PostMessageAsync(_account, "ao vivo")).DataAsync<ChatMessageOutput>();

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal("ao vivo", message.Text);
        Assert.False(strangerGot);
    }

    [Fact]
    public async Task Thirty_messages_per_minute_then_429()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        for (var i = 0; i < ChatRateLimiter.PerMinute; i++)
        {
            Assert.True((await lucas.PostMessageAsync(_account, $"m{i}")).IsSuccessStatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await lucas.PostMessageAsync(_account, "mais uma")).StatusCode);
    }

    private async Task HandleAsync(MovementChangedByOtherMessage message)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMovementChangedHandler>().HandleAsync(message, CancellationToken.None);
    }
}
