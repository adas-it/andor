using System.Threading.RateLimiting;
using Andor.Foundation.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Andor.Onboarding.RestApi;

/// <summary>Limit of the anonymous sign-up from an invite link: a fixed window per client IP.</summary>
public static class SignupRateLimits
{
    public const string FromInvitePolicy = "signup-from-invite-ip";
    public const int PermitLimit = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static FixedWindowRateLimiterOptions Options() => new()
    {
        PermitLimit = PermitLimit,
        Window = Window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    /// <summary>
    /// Registers the policy (answer 429 when it is used up). When test support is on (local e2e runs only, never in
    /// Production) the window is lifted, as Identity does for the initial password.
    /// </summary>
    public static IServiceCollection AddSignupRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
        services.AddOptions<RateLimiterOptions>().Configure<IConfiguration, IHostEnvironment>((options, configuration, environment) =>
        {
            var testSupport = TestSupportAttribute.IsEnabled(configuration, environment);
            options.AddPolicy(FromInvitePolicy, context => IpPartition(context.Connection.RemoteIpAddress?.ToString(), testSupport));
        });
        return services;
    }

    public static RateLimitPartition<string> IpPartition(string? clientIp, bool testSupport) => testSupport
        ? RateLimitPartition.GetNoLimiter("test-support")
        : RateLimitPartition.GetFixedWindowLimiter(clientIp ?? "unknown", _ => Options());
}
