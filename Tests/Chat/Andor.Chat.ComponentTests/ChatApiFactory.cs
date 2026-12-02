using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Authorizations.Domain;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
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

    public void Member(Guid accountId, TestUser user, string name, bool canView = true, bool canWrite = true)
        => Members.GetOrAdd(accountId, _ => new())[user.Id] = (name, canView, canWrite);

    public Guid Movement(Guid accountId, string name, Guid createdBy, bool deleted = false)
    {
        var id = Guid.NewGuid();
        Movements.GetOrAdd(accountId, _ => new())[id] = new ChatMovementOutput(id.ToString(), name, 120.5m, "expense", "2026-11-20", "Alimentação",
            "restaurant", "#E65100", "Restaurantes", "Nubank", deleted, createdBy.ToString());
        return id;
    }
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

/// <summary>Boots the real Chat service on an in-memory database, with Accounts faked and in-memory SignalR.</summary>
public sealed class ChatApiFactory : ComponentTestWebApplicationFactory<Program, ChatContext>
{
    public FakeAccounts Accounts { get; } = new();

    protected override string? ConnectionStringName => "Chat";

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.AddSingleton(Accounts);
        services.RemoveAll<IAccountsGateway>();
        services.AddScoped<IAccountsGateway, FakeAccountsGateway>();
    }

    public async Task<List<OutboxMessage>> OutboxAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ChatContext>();
        return context.Set<OutboxMessage>().ToList();
    }

    public async Task<List<ChatNotificationRequest>> NotificationsAsync()
        => (await OutboxAsync()).Select(o => JsonSerializer.Deserialize<ChatNotificationRequest>(o.Content)!).ToList();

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
