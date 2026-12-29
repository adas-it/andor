using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Authorizations.Domain;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Andor.Chat.Domain;
using Andor.Chat.Infrastructure;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Chat.ComponentTests;

/// <summary>What Accounts would answer: members (with view/write) and movements of each account.</summary>
public sealed class FakeAccounts
{
    public ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, (string Name, bool CanView, bool CanWrite)>> Members { get; } = new();
    public ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, ChatMovementOutput>> Movements { get; } = new();
    public ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, ChatSubjectOutput>> Assets { get; } = new();
    public ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, ChatSubjectOutput>> Projects { get; } = new();

    public void Member(Guid accountId, TestUser user, string name, bool canView = true, bool canWrite = true)
        => Members.GetOrAdd(accountId, _ => new())[user.Id] = (name, canView, canWrite);

    public Guid Movement(Guid accountId, string name, Guid createdBy, bool deleted = false)
    {
        var id = Guid.NewGuid();
        Movements.GetOrAdd(accountId, _ => new())[id] = new ChatMovementOutput(id.ToString(), name, 120.5m, "expense", "2026-11-20", "Alimentação",
            "restaurant", "#E65100", "Restaurantes", "Nubank", deleted, createdBy.ToString());
        return id;
    }

    public Guid Asset(Guid accountId, string name, string? color = "#1976D2", int? coverScene = 0, string? templateKey = "house", bool deleted = false)
    {
        var id = Guid.NewGuid();
        Assets.GetOrAdd(accountId, _ => new())[id] = new ChatSubjectOutput("asset", id.ToString(), name, color, coverScene, templateKey, deleted);
        return id;
    }

    public Guid Project(Guid accountId, string name, string? color = "#2E7D32", int? coverScene = 1, string? templateKey = "trip", bool deleted = false)
    {
        var id = Guid.NewGuid();
        Projects.GetOrAdd(accountId, _ => new())[id] = new ChatSubjectOutput("project", id.ToString(), name, color, coverScene, templateKey, deleted);
        return id;
    }
}

internal sealed class FakeSubjectsGateway(FakeAccounts accounts) : ISubjectsGateway
{
    public Task<IReadOnlyDictionary<Guid, ChatSubjectOutput>> AssetsAsync(Guid accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyDictionary<Guid, ChatSubjectOutput>>(accounts.Assets.TryGetValue(accountId, out var assets)
            ? ids.Where(id => assets.TryGetValue(id, out var a) && !a.Deleted).ToDictionary(id => id, id => assets[id])
            : new Dictionary<Guid, ChatSubjectOutput>());

    public Task<IReadOnlyDictionary<Guid, ChatSubjectOutput>> ProjectsAsync(Guid accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyDictionary<Guid, ChatSubjectOutput>>(accounts.Projects.TryGetValue(accountId, out var projects)
            ? ids.Where(id => projects.TryGetValue(id, out var p) && !p.Deleted).ToDictionary(id => id, id => projects[id])
            : new Dictionary<Guid, ChatSubjectOutput>());
}

internal sealed class FakeAccountsGateway(FakeAccounts accounts, ICurrentUserService currentUser) : IAccountsGateway
{
    public Task<ChatAccess> AccessAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var userId = currentUser.GetCurrentUser().UserId;
        return Task.FromResult(accounts.Members.TryGetValue(accountId, out var members) && members.TryGetValue(userId, out var member)
            ? new ChatAccess(true, member.CanView, member.CanView && member.CanWrite)
            : new ChatAccess(false, false, false));
    }

    public Task<IReadOnlyList<ChatMember>> MembersAsync(Guid accountId, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<ChatMember>>(accounts.Members.TryGetValue(accountId, out var members)
            ? members.Select(m => new ChatMember(m.Key, m.Value.Name, m.Value.Name[..1])).ToList()
            : []);

    public Task<IReadOnlyDictionary<Guid, ChatMovementOutput>> MovementsAsync(Guid accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyDictionary<Guid, ChatMovementOutput>>(accounts.Movements.TryGetValue(accountId, out var movements)
            ? ids.Where(movements.ContainsKey).ToDictionary(id => id, id => movements[id])
            : new Dictionary<Guid, ChatMovementOutput>());

    public Task<JsonElement?> PickerAsync(Guid accountId, string? q, int days, CancellationToken cancellationToken)
        => Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(
            accounts.Movements.TryGetValue(accountId, out var movements) ? movements.Values.Where(m => !m.Deleted).ToList() : []));
}

/// <summary>Captures Communications notifications sent by <see cref="ChatNotificationsHandler"/> during tests.</summary>
public sealed class FakeChatNotificationSender : IChatNotificationSender
{
    private readonly ConcurrentQueue<ChatNotificationRequest> _sent = new();

    public IReadOnlyList<ChatNotificationRequest> Sent => _sent.ToList();

    public Task SendAsync(ChatNotificationRequest request, CancellationToken cancellationToken)
    {
        _sent.Enqueue(request);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Test decorator around <see cref="ChatRepository"/>: after each save, dispatches newly written topic Outbox events
/// to the real <see cref="IChatRealtimeHandler"/> and <see cref="IChatNotificationsHandler"/> (mirroring Service Bus).
/// </summary>
internal sealed class InlineChatBusRepository(
    ChatContext context,
    IChatRealtimeHandler realtimeHandler,
    IChatNotificationsHandler notificationsHandler) : IChatRepository
{
    private readonly ChatRepository _inner = new(context);
    private readonly List<(string Subject, string Content)> _pending = [];

    public Task<ChatTopic?> TopicAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken) => _inner.TopicAsync(accountId, topicId, cancellationToken);
    public Task<ChatTopic?> TopicBySubjectAsync(Guid accountId, ChatSubjectType subjectType, Guid subjectId, CancellationToken cancellationToken) => _inner.TopicBySubjectAsync(accountId, subjectType, subjectId, cancellationToken);
    public Task<ChatTopic?> OpenTopicOfMovementAsync(Guid accountId, Guid movementId, CancellationToken cancellationToken) => _inner.OpenTopicOfMovementAsync(accountId, movementId, cancellationToken);
    public Task<ChatMessage?> MessageAsync(Guid accountId, Guid messageId, CancellationToken cancellationToken) => _inner.MessageAsync(accountId, messageId, cancellationToken);
    public Task<List<ChatMessage>> MessagesAsync(Guid accountId, Guid? topicId, Guid? before, int take, CancellationToken cancellationToken) => _inner.MessagesAsync(accountId, topicId, before, take, cancellationToken);
    public Task<ChatMessage?> OpeningMessageAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken) => _inner.OpeningMessageAsync(accountId, topicId, cancellationToken);
    public Task<List<ChatTopic>> TopicsAsync(Guid accountId, ChatTopicStatus? status, CancellationToken cancellationToken) => _inner.TopicsAsync(accountId, status, cancellationToken);
    public Task<Dictionary<Guid, ChatMessage>> LastMessagesAsync(Guid accountId, IReadOnlyCollection<Guid> topicIds, CancellationToken cancellationToken) => _inner.LastMessagesAsync(accountId, topicIds, cancellationToken);
    public Task<ChatMessage?> RecentSystemMessageAsync(Guid accountId, Guid movementId, Guid editorUserId, DateTime since, CancellationToken cancellationToken) => _inner.RecentSystemMessageAsync(accountId, movementId, editorUserId, since, cancellationToken);
    public Task<List<Guid>> TopicParticipantsAsync(Guid topicId, CancellationToken cancellationToken) => _inner.TopicParticipantsAsync(topicId, cancellationToken);
    public Task<ChatReadState?> ReadStateAsync(Guid userId, Guid accountId, Guid? topicId, CancellationToken cancellationToken) => _inner.ReadStateAsync(userId, accountId, topicId, cancellationToken);
    public Task<List<ChatReadState>> ReadStatesAsync(Guid userId, Guid accountId, CancellationToken cancellationToken) => _inner.ReadStatesAsync(userId, accountId, cancellationToken);
    public Task<Dictionary<Guid, int>> UnreadAsync(Guid userId, Guid accountId, IReadOnlyCollection<ChatReadState> marks, CancellationToken cancellationToken) => _inner.UnreadAsync(userId, accountId, marks, cancellationToken);
    public void Add(ChatTopic topic) => _inner.Add(topic);
    public void Add(ChatMessage message) => _inner.Add(message);
    public void Add(ChatReadState state) => _inner.Add(state);

    public void Publish<TEvent>(TEvent evt) where TEvent : class
    {
        _inner.Publish(evt);
        _pending.Add((typeof(TEvent).Name, JsonSerializer.Serialize(evt)));
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        await _inner.SaveChangesAsync(cancellationToken);
        var batch = _pending.ToList();
        _pending.Clear();
        foreach (var (subject, content) in batch)
        {
            await realtimeHandler.HandleAsync(subject, content, cancellationToken);
            await notificationsHandler.HandleAsync(subject, content, cancellationToken);
        }
    }
}

/// <summary>Boots the real Chat service on an in-memory database, with Accounts faked and in-memory SignalR.</summary>
public sealed class ChatApiFactory : ComponentTestWebApplicationFactory<Program, ChatContext>
{
    public FakeAccounts Accounts { get; } = new();
    public FakeChatNotificationSender NotificationSender { get; } = new();

    protected override string? ConnectionStringName => "Chat";

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.AddSingleton(Accounts);
        services.RemoveAll<IAccountsGateway>();
        services.AddScoped<IAccountsGateway, FakeAccountsGateway>();
        services.RemoveAll<ISubjectsGateway>();
        services.AddScoped<ISubjectsGateway, FakeSubjectsGateway>();
        services.RemoveAll<IChatNotificationSender>();
        services.AddSingleton<IChatNotificationSender>(NotificationSender);
        services.RemoveAll<IChatRepository>();
        services.AddScoped<IChatRepository, InlineChatBusRepository>();
    }

    public async Task<List<OutboxMessage>> OutboxAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ChatContext>();
        return context.Set<OutboxMessage>().ToList();
    }

    public Task<List<ChatNotificationRequest>> NotificationsAsync()
        => Task.FromResult(NotificationSender.Sent.ToList());

    public HubConnection Hub(TestUser user)
        => new HubConnectionBuilder()
            .WithUrl(new Uri(Server.BaseAddress, "hubs/chat"), options =>
            {
                options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers[TestAuthHeaders.UserId] = user.Id.ToString();
                options.Headers[TestAuthHeaders.Group] = user.Group;
                options.Headers[TestAuthHeaders.Tenant] = user.Tenant;
            })
            .Build();
}

internal static class ChatTestApi
{
    public static async Task<T> DataAsync<T>(this HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }

    public static async Task<int> ErrorAsync(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.False(response.IsSuccessStatusCode, body);
        using var doc = JsonDocument.Parse(body);
        var code = doc.RootElement.GetProperty("errors")[0].GetProperty("code");
        return code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
    }

    public static Task<HttpResponseMessage> PostMessageAsync(this HttpClient client, Guid accountId, string text, Guid? movementId = null)
        => client.PostAsJsonAsync($"v1/account/{accountId}/messages", new PostMessageInput(text, movementId));
}
