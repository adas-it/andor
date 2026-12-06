using System.Security.Claims;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Realtime;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.RestApi;

/// <summary>
/// Real time of an account, at <c>/accounts/hubs/account</c> behind the gateway. Authenticated with the same JWT
/// (<c>access_token</c> in the query string for WebSocket). A client joins the group of the selected account once the
/// server checked <c>transactions.view</c>; then it gets <c>accountChanged(accountId, kinds, byUserId)</c> whenever
/// something of the account is saved (movements, categories, members...) and when the projected balance moves
/// (<c>cashflow</c>). The event carries no data: the client reads it again through REST.
/// </summary>
[Authorize]
public sealed class AccountHub(IServiceProvider services, IUserContextAccessor users, ILogger<AccountHub> logger) : Hub
{
    public const string Path = "/hubs/account";

    public const string ChangedEvent = "accountChanged";

    /// <summary>Joins <c>account:{id}</c>; false (and no join) when the caller may not read the account's movements.</summary>
    public async Task<bool> JoinAccount(Guid accountId)
    {
        // Hub invocations carry no request: the caller comes from the connection. Set it before anything resolves the
        // tenant DbContext (it picks the database from the current user).
        if (UserOf(Context.User) is not { } user)
        {
            return false;
        }

        users.CurrentUser = user;
        var permissions = services.GetRequiredService<IMemberPermissions>();
        if (!await permissions.HasAsync(accountId, user.UserId, AccountPermissions.Transactions.View, Context.ConnectionAborted))
        {
            logger.LogWarning("Account hub: join to account {AccountId} refused for user {UserId}.", accountId, user.UserId);
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, AccountRealtimeGroups.Account(accountId), Context.ConnectionAborted);
        return true;
    }

    public Task LeaveAccount(Guid accountId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, AccountRealtimeGroups.Account(accountId), Context.ConnectionAborted);

    private static ApplicationUser? UserOf(ClaimsPrincipal? principal)
    {
        var sub = principal?.FindFirst("sub")?.Value ?? principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (principal?.Identity?.IsAuthenticated != true || !Guid.TryParse(sub, out var userId) || userId == Guid.Empty)
        {
            return null;
        }

        var group = principal.FindFirst("groups")?.Value ?? principal.FindFirst("role")?.Value ?? "Users";
        var tenant = principal.FindFirst("tenant_id")?.Value ?? principal.FindFirst("organization")?.Value ?? "TenantA";
        return new ApplicationUser(userId, group, true, tenant);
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
}

public sealed class SignalRAccountRealtimeNotifier(IHubContext<AccountHub> hub) : IAccountRealtimeNotifier
{
    public Task ChangedAsync(Guid accountId, IReadOnlyCollection<string> kinds, Guid? byUserId, CancellationToken cancellationToken)
        => hub.Clients.Group(AccountRealtimeGroups.Account(accountId))
            .SendAsync(AccountHub.ChangedEvent, accountId, kinds, byUserId, cancellationToken);
}
