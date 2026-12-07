using System.Threading.RateLimiting;
using Andor.Foundation.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Andor.Onboarding.RestApi;

/// <summary>
/// Limit of the anonymous sign-up endpoints: one fixed window for all callers of each. The per-client limit is at the
/// edge (the reverse proxy, which sees the client IP); behind it every caller has the proxy's address, so this is only a
/// cap against abuse and overload of whoever calls the service directly.
/// </summary>
public static class SignupRateLimits
{
    public const string FromInvitePolicy = "signup-from-invite-global";

    /// <summary>Start and verify. The limit per e-mail is in the sign-up itself.</summary>
    public const string CodePolicy = "signup-code-global";
    public const int PermitLimit = 300;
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
            options.AddPolicy(FromInvitePolicy, _ => GlobalPartition(testSupport));
            options.AddPolicy(CodePolicy, _ => GlobalPartition(testSupport));
        });
        return services;
    }

    public static RateLimitPartition<string> GlobalPartition(bool testSupport) => testSupport
        ? RateLimitPartition.GetNoLimiter("test-support")
        : RateLimitPartition.GetFixedWindowLimiter("all", _ => Options());
}
