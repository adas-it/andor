using Andor.Chat.Application;
using Andor.Chat.Contracts;
using System.Security.Claims;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Andor.Chat.RestApi;

/// <summary>
/// Real time of the chat (spec chat-conta §2.2), at <c>/chat/hubs/chat</c> behind the gateway. Authenticated with the
/// same JWT (<c>access_token</c> in the query string for WebSocket). A client joins the group of the selected account;
/// the server checks <c>chat.view</c> in Accounts first. Events: messageCreated, messageUpdated, messageDeleted,
/// topicUpdated, unreadChanged.
/// </summary>
[Authorize]
public sealed class ChatHub(IChatService chat, IUserContextAccessor users, ChatCallerContext caller, ILogger<ChatHub> logger)
    : Hub
{
    public const string Path = "/hubs/chat";

    /// <summary>The user's JWT kept on the connection at negotiate time (Azure SignalR mode).</summary>
    public const string UserTokenClaim = "chat_user_token";

    /// <summary>Joins <c>account:{id}</c>; false (and no join) when the caller may not read that chat.</summary>
    public async Task<bool> JoinAccount(Guid accountId)
    {
        UseCaller();
        if (!await chat.CanViewAsync(accountId, Context.ConnectionAborted))
        {
            logger.LogWarning(
                "Chat hub: join to account {AccountId} refused for connection {ConnectionId} (no chat.view, or Accounts did not accept the token: {HasToken}).",
                accountId, Context.ConnectionId, !string.IsNullOrWhiteSpace(caller.BearerToken));
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, ChatGroups.Account(accountId), Context.ConnectionAborted);
        return true;
    }

    /// <summary>Hub invocations carry no HttpContext: the caller and their token come from the connection.</summary>
    private void UseCaller()
    {
        var principal = Context.User;
        var sub = principal?.FindFirst("sub")?.Value ?? principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (principal?.Identity?.IsAuthenticated == true && Guid.TryParse(sub, out var userId) && userId != Guid.Empty)
        {
            var group = principal.FindFirst("groups")?.Value ?? principal.FindFirst("role")?.Value ?? "Users";
            var tenant = principal.FindFirst("tenant_id")?.Value ?? "TenantA";
            users.CurrentUser = new ApplicationUser(userId, group, true, tenant);
        }

        // Azure SignalR: the JWT kept at negotiate. In-memory SignalR: the connection's own header or access_token.
        caller.BearerToken = principal?.FindFirst(UserTokenClaim)?.Value is { Length: > 0 } kept
            ? kept
            : BearerTokenOf(Context.GetHttpContext()?.Request);
    }

    /// <summary>The bearer token of a request: the Authorization header, or <c>access_token</c> of the query string.</summary>
    public static string? BearerTokenOf(HttpRequest? request)
    {
        var header = request?.Headers.Authorization.ToString();
        if (header is { Length: > 7 } && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return header[7..];
        }

        return request?.Query["access_token"].ToString() is { Length: > 0 } token ? token : null;
    }

    public Task LeaveAccount(Guid accountId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, ChatGroups.Account(accountId), Context.ConnectionAborted);
}

public static class ChatHubEvents
{
    public const string MessageCreated = "messageCreated";
    public const string MessageUpdated = "messageUpdated";
    public const string MessageDeleted = "messageDeleted";
    public const string TopicUpdated = "topicUpdated";
    public const string UnreadChanged = "unreadChanged";
}

public sealed class SignalRChatNotifier(IHubContext<ChatHub> hub) : IChatNotifier
{
    public Task MessageCreatedAsync(Guid accountId, ChatMessageOutput message, CancellationToken cancellationToken)
        => Group(accountId).SendAsync(ChatHubEvents.MessageCreated, accountId, message, cancellationToken);

    public Task MessageUpdatedAsync(Guid accountId, ChatMessageOutput message, CancellationToken cancellationToken)
        => Group(accountId).SendAsync(ChatHubEvents.MessageUpdated, accountId, message, cancellationToken);

    public Task MessageDeletedAsync(Guid accountId, Guid messageId, Guid? topicId, CancellationToken cancellationToken)
        => Group(accountId).SendAsync(ChatHubEvents.MessageDeleted, accountId, new { id = messageId, topicId }, cancellationToken);

    public Task TopicUpdatedAsync(Guid accountId, ChatTopicRefOutput topic, CancellationToken cancellationToken)
        => Group(accountId).SendAsync(ChatHubEvents.TopicUpdated, accountId, topic, cancellationToken);

    public Task UnreadChangedAsync(Guid accountId, CancellationToken cancellationToken)
        => Group(accountId).SendAsync(ChatHubEvents.UnreadChanged, accountId, cancellationToken);

    private IClientProxy Group(Guid accountId) => hub.Clients.Group(ChatGroups.Account(accountId));
}
