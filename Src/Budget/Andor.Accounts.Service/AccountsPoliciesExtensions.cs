using System.Security.Claims;
using Andor.Accounts.RestApi;
using OpenIddict.Abstractions;

namespace Andor.Accounts.Service;

public static class AccountsPoliciesExtensions
{
    /// <summary>Identity's administrator group (ADR-0007).</summary>
    public static readonly string[] DefaultAdministratorGroups = ["Admin"];

    public static IServiceCollection AddAccountsPolicies(this IServiceCollection services, IConfiguration configuration)
    {
        var administratorGroups = configuration.GetSection("Authorization:AdministratorGroups").Get<string[]>()
            ?? DefaultAdministratorGroups;

        services.AddAuthorization(options => options.AddPolicy(AccountsPolicies.Admin, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.HasScope(AccountsPolicies.AdminScope)
                && context.User.Claims.Any(claim =>
                    (claim.Type == "groups" || claim.Type == OpenIddictConstants.Claims.Role || claim.Type == ClaimTypes.Role)
                    && administratorGroups.Contains(claim.Value, StringComparer.OrdinalIgnoreCase)))));

        return services;
    }
}
