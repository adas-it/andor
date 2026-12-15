using System.Net;
using System.Net.Http.Json;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Andor.ComponentTests.Common;

namespace Andor.Chat.ComponentTests;

/// <summary>Chat service paths beyond the happy ones: denials, unknown ids, notices, previews and the system lines.</summary>
public sealed class ChatServiceBranchTests : IAsyncLifetime
{
    private const int TopicNotFound = 17_008;
    private const int MessageNotFound = 17_009;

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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Viewer_without_write_cannot_reply_resolve_edit_or_delete()
    {
        var movement = _factory.Accounts.Movement(_account, "Luz", Lucas.Id);
        var opening = await (await _factory.CreateAuthenticatedClient(Ana).PostMessageAsync(_account, "alta", movement)).DataAsync<ChatMessageOutput>();
        var topic = opening.Topic!.Id;
        var bia = _factory.CreateAuthenticatedClient(Bia);

        (await bia.PostAsJsonAsync($"v1/account/{_account}/topics/{topic}/messages", new PostMessageInput("oi"), Ct)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await bia.PostAsync($"v1/account/{_account}/topics/{topic}/resolve", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bia.PatchAsJsonAsync($"v1/account/{_account}/messages/{opening.Id}", new EditMessageInput("x"), Ct)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await bia.DeleteAsync($"v1/account/{_account}/messages/{opening.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Non_member_cannot_mark_messages_as_read()
    {
        var response = await _factory.CreateAuthenticatedClient(Stranger)
            .PostAsJsonAsync($"v1/account/{_account}/read", new ReadInput(null, Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_message_only_moves_the_read_marker_of_its_own_topic()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var movement = _factory.Accounts.Movement(_account, "Luz", Lucas.Id);
        var opening = await (await _factory.CreateAuthenticatedClient(Ana).PostMessageAsync(_account, "alta", movement)).DataAsync<ChatMessageOutput>();
        var topic = Guid.Parse(opening.Topic!.Id.ToString()!);
        // the message that opens a topic stays in the general chat; the reply is the one that belongs to the topic
        var reply = await (await lucas.PostAsJsonAsync($"v1/account/{_account}/topics/{topic}/messages", new PostMessageInput("resposta"), Ct))
            .DataAsync<ChatMessageOutput>();
        var inTopic = Guid.Parse(reply.Id.ToString()!);
        var inGeneral = Guid.Parse(opening.Id.ToString()!);
        Task<HttpResponseMessage> Read(Guid? topicId, Guid messageId)
            => lucas.PostAsJsonAsync($"v1/account/{_account}/read", new ReadInput(topicId, messageId), Ct);

        (await (await Read(null, inTopic)).ErrorAsync()).Should().Be(MessageNotFound);
        (await (await Read(topic, inGeneral)).ErrorAsync()).Should().Be(MessageNotFound);
        (await Read(topic, inTopic)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Read(null, inGeneral)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unknown_topic_or_message_is_reported_for_each_operation()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var unknown = Guid.NewGuid();

        (await (await lucas.GetAsync($"v1/account/{_account}/topics/{unknown}", Ct)).ErrorAsync()).Should().Be(TopicNotFound);
        (await (await lucas.PostAsJsonAsync($"v1/account/{_account}/topics/{unknown}/messages", new PostMessageInput("oi"), Ct)).ErrorAsync())
            .Should().Be(TopicNotFound);
        (await (await lucas.PostAsync($"v1/account/{_account}/topics/{unknown}/resolve", null, Ct)).ErrorAsync()).Should().Be(TopicNotFound);
        (await (await lucas.PostAsJsonAsync($"v1/account/{_account}/read", new ReadInput(null, unknown), Ct)).ErrorAsync()).Should().Be(MessageNotFound);
        (await (await lucas.PatchAsJsonAsync($"v1/account/{_account}/messages/{unknown}", new EditMessageInput("x"), Ct)).ErrorAsync())
            .Should().Be(MessageNotFound);
    }

    [Fact]
    public async Task Mention_notifies_the_mentioned_member_but_never_the_author()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);

        await (await lucas.PostMessageAsync(_account, "@Ana e @lucas, vejam isso")).DataAsync<ChatMessageOutput>();

        var notice = (await _factory.NotificationsAsync()).Should().ContainSingle(n => n.Type == ChatNotificationTypes.Mention).Subject;
        notice.UserId.Should().Be(Ana.Id);
        notice.Channels.Should().Equal("in_app");
        notice.Values["<author>"].Should().Be("Lucas Silva");
        notice.Values["<link>"].Should().Be("/chat");
    }

    [Fact]
    public async Task Mention_in_a_reply_links_to_the_topic()
    {
        var movement = _factory.Accounts.Movement(_account, "Luz", Ana.Id);
        var opening = await (await _factory.CreateAuthenticatedClient(Lucas).PostMessageAsync(_account, "alta?", movement)).DataAsync<ChatMessageOutput>();
        var topic = opening.Topic!.Id;

        await (await _factory.CreateAuthenticatedClient(Ana).PostAsJsonAsync($"v1/account/{_account}/topics/{topic}/messages",
            new PostMessageInput("@Lucas sim"), Ct)).DataAsync<ChatMessageOutput>();

        var notices = await _factory.NotificationsAsync();
        notices.Should().ContainSingle(n => n.Type == ChatNotificationTypes.Mention && n.UserId == Lucas.Id)
            .Which.Values["<link>"].Should().Be($"/chat?topic={topic}");
        notices.Should().ContainSingle(n => n.Type == ChatNotificationTypes.TopicReply && n.UserId == Lucas.Id);
    }

    [Fact]
    public async Task Asking_about_ones_own_or_a_foreign_movement_sends_no_topic_notice()
    {
        var own = _factory.Accounts.Movement(_account, "Meu", Lucas.Id);
        var outsider = _factory.Accounts.Movement(_account, "De fora", Guid.NewGuid());
        var lucas = _factory.CreateAuthenticatedClient(Lucas);

        var first = await (await lucas.PostMessageAsync(_account, "sobre o meu", own)).DataAsync<ChatMessageOutput>();
        var second = await (await lucas.PostMessageAsync(_account, "sobre o de fora", outsider)).DataAsync<ChatMessageOutput>();

        first.Topic.Should().NotBeNull();
        second.Topic.Should().NotBeNull();
        (await _factory.NotificationsAsync()).Should().NotContain(n => n.Type == ChatNotificationTypes.TopicOpened);
    }

    [Fact]
    public async Task Topic_list_filters_by_status_and_previews_the_last_message()
    {
        var empty = await (await _factory.CreateAuthenticatedClient(Lucas).GetAsync($"v1/account/{_account}/topics", Ct))
            .DataAsync<List<ChatTopicListItemOutput>>();
        empty.Should().BeEmpty();

        var open = _factory.Accounts.Movement(_account, "Aberto", Ana.Id);
        var closed = _factory.Accounts.Movement(_account, "Fechado", Ana.Id);
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var longText = new string('a', 100);
        await (await lucas.PostMessageAsync(_account, longText, open)).DataAsync<ChatMessageOutput>();
        var other = await (await lucas.PostMessageAsync(_account, "curto", closed)).DataAsync<ChatMessageOutput>();
        await (await lucas.PostAsync($"v1/account/{_account}/topics/{other.Topic!.Id}/resolve", null, Ct)).DataAsync<ChatTopicRefOutput>();

        var all = await (await lucas.GetAsync($"v1/account/{_account}/topics", Ct)).DataAsync<List<ChatTopicListItemOutput>>();
        var onlyOpen = await (await lucas.GetAsync($"v1/account/{_account}/topics?status=open", Ct)).DataAsync<List<ChatTopicListItemOutput>>();
        var onlyResolved = await (await lucas.GetAsync($"v1/account/{_account}/topics?status=RESOLVED", Ct)).DataAsync<List<ChatTopicListItemOutput>>();

        all.Select(t => t.Status).Should().Equal("open", "resolved");
        onlyOpen.Should().ContainSingle().Which.Movement!.Name.Should().Be("Aberto");
        onlyResolved.Should().ContainSingle().Which.Movement!.Name.Should().Be("Fechado");
        // the opening message lives in the "Geral": the topic's last message is the system line of the resolution
        onlyResolved.Single().Preview.Should().Be("Marcado como resolvido por Lucas Silva");
    }

    [Fact]
    public async Task Topic_preview_is_cut_at_80_characters_prefixed_by_the_first_name_and_empty_when_deleted()
    {
        var movement = _factory.Accounts.Movement(_account, "Mercado", Lucas.Id);
        var ana = _factory.CreateAuthenticatedClient(Ana);
        var opening = await (await ana.PostMessageAsync(_account, "abertura", movement)).DataAsync<ChatMessageOutput>();
        var topic = opening.Topic!.Id;
        var reply = await (await _factory.CreateAuthenticatedClient(Lucas).PostAsJsonAsync($"v1/account/{_account}/topics/{topic}/messages",
            new PostMessageInput(new string('b', 100)), Ct)).DataAsync<ChatMessageOutput>();

        var before = await (await ana.GetAsync($"v1/account/{_account}/topics", Ct)).DataAsync<List<ChatTopicListItemOutput>>();
        before.Single().Preview.Should().Be("Lucas: " + new string('b', 80) + "…");

        (await _factory.CreateAuthenticatedClient(Lucas).DeleteAsync($"v1/account/{_account}/messages/{reply.Id}", Ct)).IsSuccessStatusCode.Should().BeTrue();
        var after = await (await ana.GetAsync($"v1/account/{_account}/topics", Ct)).DataAsync<List<ChatTopicListItemOutput>>();
        after.Single().Preview.Should().BeEmpty();
    }

    [Fact]
    public async Task Edited_message_comes_back_changed_and_marked_as_edited()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var posted = await (await lucas.PostMessageAsync(_account, "antes")).DataAsync<ChatMessageOutput>();

        var edited = await (await lucas.PatchAsJsonAsync($"v1/account/{_account}/messages/{posted.Id}", new EditMessageInput(" depois "), Ct))
            .DataAsync<ChatMessageOutput>();

        edited.Text.Should().Be("depois");
        edited.EditedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Deleted_message_reads_back_without_text()
    {
        var lucas = _factory.CreateAuthenticatedClient(Lucas);
        var posted = await (await lucas.PostMessageAsync(_account, "segredo")).DataAsync<ChatMessageOutput>();

        var deleted = await (await lucas.DeleteAsync($"v1/account/{_account}/messages/{posted.Id}", Ct)).DataAsync<ChatMessageOutput>();
        var page = await (await lucas.GetAsync($"v1/account/{_account}/messages", Ct)).DataAsync<ChatMessagesOutput>();

        deleted.Deleted.Should().BeTrue();
        deleted.Text.Should().BeEmpty();
        page.Items.Should().ContainSingle().Which.Text.Should().BeEmpty();
    }

    [Fact]
    public async Task Picker_comes_back_empty_when_the_account_has_no_movements()
    {
        var response = await _factory.CreateAuthenticatedClient(Lucas).GetAsync($"v1/account/{_account}/movement-picker", Ct);

        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("[]");
    }
}
