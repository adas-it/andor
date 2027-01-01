using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authentication.Jwt;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Microsoft.AspNetCore.Http;
using OpenIddict.Abstractions;

namespace Andor.Accounts.RestApi.Mcp;

/// <summary>What the connection and the person of the token may do, checked by every tool before anything else.</summary>
public sealed class McpAccess(IMemberPermissions permissions, ICurrentUserService currentUser, IHttpContextAccessor http)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public const string NoAccess = """{"error":"not_found_or_no_access"}""";

    public const string NoWrite =
        """{"error":"read_only_connection","how_to_fix":"Remove the Lemven connector in Claude, add it again and allow changes."}""";

    public const string NoPlanning =
        """{"error":"connection_without_planning","how_to_fix":"This connection was allowed before these tools existed. Remove the Lemven connector in Claude, add it again and allow it."}""";

    public ApplicationUser User => currentUser.GetCurrentUser();

    /// <summary>The account, when the person has the permission there.</summary>
    public async Task<AccountId?> AccountAsync(string accountId, string permission, CancellationToken cancellationToken)
    {
        var userId = User.UserId;
        return Guid.TryParse(accountId, out var id) && userId != Guid.Empty
                                                    && await permissions.HasAsync(id, userId, permission, cancellationToken)
            ? AccountId.Load(id)
            : null;
    }

    /// <summary>The account, when the connection may change things and the person may do it there.</summary>
    public async Task<(AccountId? Id, string? Error)> WritableAsync(string accountId, string permission, CancellationToken cancellationToken)
        => HasScope(McpTokens.WriteScope) ? await FoundAsync(accountId, permission, cancellationToken) : (null, NoWrite);

    /// <summary>As above, for what the first consent screen did not name (<see cref="McpTokens.PlanningScope"/>).</summary>
    public async Task<(AccountId? Id, string? Error)> PlanningAsync(string accountId, bool changes, CancellationToken cancellationToken,
        string? permission = null)
    {
        if (!HasScope(McpTokens.PlanningScope))
        {
            return (null, NoPlanning);
        }

        permission ??= changes ? AccountPermissions.Budgets.Edit : AccountPermissions.Budgets.View;
        return changes
            ? await WritableAsync(accountId, permission, cancellationToken)
            : await FoundAsync(accountId, permission, cancellationToken);
    }

    public static string Error(string code) => Answer(new { error = code });

    public static string Answer(object value) => JsonSerializer.Serialize(value, Json);

    public static string Refused(IEnumerable<string> errors) => Answer(new { ok = false, errors = errors.ToArray() });

    private bool HasScope(string scope) => http.HttpContext?.User.HasScope(scope) == true;

    private async Task<(AccountId? Id, string? Error)> FoundAsync(string accountId, string permission, CancellationToken cancellationToken)
        => await AccountAsync(accountId, permission, cancellationToken) is { } id ? (id, null) : (null, NoAccess);
}
