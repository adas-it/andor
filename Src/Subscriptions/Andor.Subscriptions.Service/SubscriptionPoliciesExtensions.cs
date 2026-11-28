using System.Security.Claims;
using Andor.Subscriptions.RestApi;
using OpenIddict.Abstractions;

namespace Andor.Subscriptions.Service;

public static class SubscriptionPoliciesExtensions
{
    /// <summary>Identity's administrator group (ADR-0007).</summary>
    public static readonly string[] DefaultAdministratorGroups = ["Admin"];

    public static IServiceCollection AddSubscriptionPolicies(this IServiceCollection services, IConfiguration configuration)
    {
        var administratorGroups = configuration.GetSection("Authorization:AdministratorGroups").Get<string[]>()
            ?? DefaultAdministratorGroups;

        services.AddAuthorization(options =>
        {
            options.AddPolicy(SubscriptionPolicies.Admin, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    context.User.HasScope(SubscriptionPolicies.AdminScope) && IsInAnyGroup(context.User, administratorGroups)));

            options.AddPolicy(SubscriptionPolicies.Read, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    context.User.HasScope(SubscriptionPolicies.ReadScope) || context.User.HasScope(SubscriptionPolicies.AdminScope)));
        });

        return services;
    }

    /// <summary>Tokens carry the <c>groups</c> claim (ADR-0007); older tokens and external principals carry roles.</summary>
    public static bool IsInAnyGroup(ClaimsPrincipal user, IReadOnlyCollection<string> groups)
        => user.Claims.Any(claim =>
            (claim.Type == "groups" || claim.Type == OpenIddictConstants.Claims.Role || claim.Type == ClaimTypes.Role)
            && groups.Contains(claim.Value, StringComparer.OrdinalIgnoreCase));
}
