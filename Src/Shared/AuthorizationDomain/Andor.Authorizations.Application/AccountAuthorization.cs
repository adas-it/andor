using System.Text.Json;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Authorizations.Domain.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Andor.Authorizations.Application;

/// <summary>The caller's place in one budget: their role and who pays for the budget.</summary>
public sealed record AccountAccess(Guid AccountId, Guid UserId, string Role, Guid BillingOwnerId);

/// <summary>Implemented by the module that owns budgets (Budget). Never cached: removing a member must apply at once.</summary>
public interface IAccountAccessResolver
{
    /// <summary>Null when the budget does not exist or the user is not one of its members.</summary>
    Task<AccountAccess?> ResolveAsync(Guid accountId, Guid userId, CancellationToken cancellationToken);
}

/// <summary>Role → permission matrix configured in the Admin Portal ("Account roles").</summary>
public interface IPermissionService
{
    Task<bool> HasPermissionAsync(string role, string permission, CancellationToken cancellationToken);

    Task<IReadOnlySet<string>> GetPermissionsAsync(string role, CancellationToken cancellationToken);
}

/// <summary>
/// The plan and entitlement values that apply to a paying user. <see cref="IsResolved"/> is false while the module has
/// not received the plans from Subscriptions yet: features are then off (fail closed) and limits are not enforced, so
/// a messaging outage does not stop people from using their budgets (ADR-0010).
/// </summary>
public sealed record EffectiveEntitlements(
    Guid BillingOwnerId,
    string PlanCode,
    string PlanName,
    IReadOnlyDictionary<string, EntitlementValue> Values,
    bool IsResolved = true)
{
    /// <summary>The limit to enforce on creation, or null when it must not be enforced (plans unknown yet).</summary>
    public LimitValue? EnforceableLimit(string key) => IsResolved ? Limit(key) : null;

    public bool HasFeature(string key) => Values.GetValueOrDefault(key) is FeatureValue { Enabled: true };

    /// <summary>Unknown keys fail closed (limit 0).</summary>
    public LimitValue Limit(string key) => Values.GetValueOrDefault(key) as LimitValue ?? new LimitValue(0);
}

/// <summary>Entitlements of a billing owner, from the module's local copy of the Subscriptions data (ADR-0010).</summary>
public interface IEntitlementService
{
    Task<EffectiveEntitlements> GetForBillingOwnerAsync(Guid billingOwnerId, CancellationToken cancellationToken);
}

/// <summary>Requirement behind every <see cref="AccountOperation"/> policy.</summary>
public sealed class AccountOperationRequirement(AccountOperation operation) : IAuthorizationRequirement
{
    public AccountOperation Operation { get; } = operation;
}

/// <summary>Why an account operation was refused; turned into the HTTP response by <see cref="AccountAuthorizationResultHandler"/>.</summary>
public static class AccountAuthorizationFailures
{
    public const string NotMember = "account.not_member";
    public const string MissingAccount = "account.missing_id";
    public const string PermissionDenied = "account.permission_denied";
    public const string FeatureRequired = "account.feature_required";
}

/// <summary>
/// <c>Allowed = Authenticated ∧ MemberOfBudget ∧ RoleHasPermission ∧ PlanHasFeature</c>. The budget id always comes from the
/// route (<c>{accountId}</c> or <c>{id}</c>) or the <c>accountId</c> query parameter, never from the token.
/// </summary>
public sealed class AccountOperationHandler(
    IHttpContextAccessor httpContextAccessor,
    ICurrentUserService currentUser,
    IAccountAccessResolver accessResolver,
    IPermissionService permissions,
    IEntitlementService entitlements) : AuthorizationHandler<AccountOperationRequirement>
{
    public const string AccessItemKey = "Andor.AccountAccess";

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AccountOperationRequirement requirement)
    {
        var user = currentUser.GetCurrentUser();
        var http = httpContextAccessor.HttpContext;
        if (!user.IsAuthenticated || http is null)
        {
            return;
        }

        if (AccountIdOf(http) is not { } accountId)
        {
            context.Fail(new AuthorizationFailureReason(this, AccountAuthorizationFailures.MissingAccount));
            return;
        }

        var cancellation = http.RequestAborted;
        var access = await accessResolver.ResolveAsync(accountId, user.UserId, cancellation);
        if (access is null)
        {
            context.Fail(new AuthorizationFailureReason(this, AccountAuthorizationFailures.NotMember));
            return;
        }

        http.Items[AccessItemKey] = access;
        var operation = requirement.Operation;

        if (!await permissions.HasPermissionAsync(access.Role, operation.Permission, cancellation))
        {
            context.Fail(new AuthorizationFailureReason(this, $"{AccountAuthorizationFailures.PermissionDenied}:{operation.Permission}"));
            return;
        }

        if (operation.Feature is { } feature
            && !(await entitlements.GetForBillingOwnerAsync(access.BillingOwnerId, cancellation)).HasFeature(feature))
        {
            context.Fail(new AuthorizationFailureReason(this, $"{AccountAuthorizationFailures.FeatureRequired}:{feature}"));
            return;
        }

        context.Succeed(requirement);
    }

    public static Guid? AccountIdOf(HttpContext http)
    {
        foreach (var key in new[] { "accountId", "id" })
        {
            if (http.Request.RouteValues.TryGetValue(key, out var value) && Guid.TryParse(value?.ToString(), out var id))
            {
                return id;
            }
        }

        return Guid.TryParse(http.Request.Query["accountId"].ToString(), out var queryId) ? queryId : null;
    }
}

/// <summary>Resolves policy names that are <see cref="AccountOperations"/> into a requirement; anything else as usual.</summary>
public sealed class AccountOperationPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    private readonly AuthorizationOptions _options = options.Value;

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (AccountOperations.Find(policyName) is not { } operation)
        {
            return await base.GetPolicyAsync(policyName);
        }

        // Same authentication as plain [Authorize] (the default policy's schemes), plus the operation.
        var builder = new AuthorizationPolicyBuilder(_options.DefaultPolicy.AuthenticationSchemes.ToArray())
            .RequireAuthenticatedUser()
            .AddRequirements(new AccountOperationRequirement(operation));
        return builder.Build();
    }
}

/// <summary>
/// Not a member → 404 (do not reveal that the budget exists). Missing permission or plan feature → 403 with an error the
/// front end can use to show an upgrade message. Body shape follows <c>DefaultResponse</c>.
/// </summary>
public sealed class AccountAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        var reason = authorizeResult.AuthorizationFailure?.FailureReasons
            .Select(r => r.Message)
            .FirstOrDefault(m => m.StartsWith("account.", StringComparison.Ordinal));

        if (!authorizeResult.Forbidden || reason is null)
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        var (status, code, message) = reason switch
        {
            AccountAuthorizationFailures.NotMember => (StatusCodes.Status404NotFound, 16_000, "Budget not found."),
            AccountAuthorizationFailures.MissingAccount => (StatusCodes.Status400BadRequest, 16_001, "An account id is required."),
            _ when reason.StartsWith(AccountAuthorizationFailures.PermissionDenied, StringComparison.Ordinal)
                => (StatusCodes.Status403Forbidden, 16_002, "Your role in this budget does not allow this action."),
            _ => (StatusCodes.Status403Forbidden, 16_003, "The plan of this budget does not include this feature."),
        };

        var detail = reason.Contains(':') ? reason[(reason.IndexOf(':') + 1)..] : string.Empty;
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new
        {
            data = (object?)null,
            traceId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? string.Empty,
            errors = new[] { new { code, message, innerMessage = detail } },
            warnings = Array.Empty<object>(),
            infos = Array.Empty<object>(),
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web), context.RequestAborted);
    }
}

public static class AccountAuthorizationExtensions
{
    /// <summary>
    /// Enables <c>[Authorize(Policy = AccountOperations.X)]</c>. The module registers its
    /// <see cref="IAccountAccessResolver"/>, <see cref="IPermissionService"/> and <see cref="IEntitlementService"/>.
    /// </summary>
    public static IServiceCollection AddAccountAuthorization(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IAuthorizationPolicyProvider, AccountOperationPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, AccountOperationHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AccountAuthorizationResultHandler>();
        return services;
    }
}
