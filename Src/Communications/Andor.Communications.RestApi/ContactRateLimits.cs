using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.RestApi;

/// <summary>A signed-in user can write to the team a few times an hour; each message is an e-mail we receive.</summary>
public static class ContactRateLimits
{
    public const string Policy = "contact-per-user";
    public const int PermitLimit = 5;

    public static IServiceCollection AddContactRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Policy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value ?? context.User.Identity?.Name ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = PermitLimit, Window = TimeSpan.FromHours(1) }));
        });

        return services;
    }
}
