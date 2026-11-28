using Andor.Authorizations.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Authorizations.Application;

public static class AuthorizationExtensions
{
    public static IServiceCollection UseAuthorizations(this IServiceCollection services)
    {
        return services.AddHttpContextAccessor()
            .AddScoped<ICurrentUserService, CurrentUserService>()
            .AddSingleton<IUserContextAccessor, UserContextAccessor>();
    }
}
