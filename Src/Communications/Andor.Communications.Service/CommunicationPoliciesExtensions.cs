using System.Security.Claims;
using Andor.Communications.RestApi;
using OpenIddict.Abstractions;

namespace Andor.Communications.Service;

public static class CommunicationPoliciesExtensions
{
    public static readonly string[] DefaultAdministratorGroups = ["Administrador", "Administrador Senior"];

    public static IServiceCollection AddCommunicationPolicies(this IServiceCollection services,
        IConfiguration configuration)
    {
        var administratorGroups = configuration.GetSection("Authorization:AdministratorGroups").Get<string[]>()
            ?? DefaultAdministratorGroups;

        services.AddAuthorization(options =>
        {
            options.AddPolicy(CommunicationPolicies.Send, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    context.User.HasScope(CommunicationPolicies.WriteScope)
                    || context.User.HasScope(CommunicationPolicies.AdminScope)));

            options.AddPolicy(CommunicationPolicies.Admin, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    context.User.HasScope(CommunicationPolicies.AdminScope)
                    && IsInAnyGroup(context.User, administratorGroups)));
        });

        return services;
    }

    public static bool IsInAnyGroup(ClaimsPrincipal user, IReadOnlyCollection<string> groups)
        => user.Claims.Any(c =>
            (c.Type == OpenIddictConstants.Claims.Role || c.Type == ClaimTypes.Role)
            && groups.Contains(c.Value, StringComparer.OrdinalIgnoreCase));
}
