using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace Andor.Admin.ReverseProxy.Yarp;

/// <summary>
/// Per-client limits of the anonymous invite endpoints (Epic #278), applied here at the edge: the only place that sees
/// the client's address. Behind the proxy every request reaches the services from the proxy's address, so the services
/// keep only a global cap. The routes that use these policies are in appsettings.json (<c>RateLimiterPolicy</c>).
/// </summary>
public static class EdgeRateLimits
{
    /// <summary><c>POST /accounts/v1/invites/preview</c>: opening an invite link.</summary>
    public const string InvitePreviewPolicy = "edge-invite-preview";

    /// <summary><c>POST /onboarding/v1/onboarding/from-invite</c>: the sign-up from an invite link.</summary>
    public const string InviteSignupPolicy = "edge-invite-signup";

    public const int InvitePreviewPermitLimit = 20;
    public const int InviteSignupPermitLimit = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>Same switch as the services' TestSupportAttribute: local e2e runs only, never in Production.</summary>
    public const string TestSupportSettingKey = "TestSupport:Enabled";

    /// <summary>
    /// The client's address comes from the X-Forwarded-For that Azure App Service's front end adds. Only the last hop is
    /// taken (<see cref="ForwardedHeadersOptions.ForwardLimit"/> = 1): that is the entry the front end wrote, so an
    /// X-Forwarded-For sent by the client itself (earlier entries) is ignored and cannot pick another bucket. The front
    /// end's addresses are not fixed, hence no known proxies or networks.
    /// </summary>
    public static IServiceCollection AddClientAddressFromAppService(this IServiceCollection services)
        => services.Configure<ForwardedHeadersOptions>(ConfigureForwardedHeaders);

    public static void ConfigureForwardedHeaders(ForwardedHeadersOptions options)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }

    /// <summary>Registers both policies; a request over the limit gets 429.</summary>
    public static IServiceCollection AddEdgeRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
        services.AddOptions<RateLimiterOptions>().Configure<IConfiguration, IHostEnvironment>((options, configuration, environment) =>
        {
            var testSupport = IsTestSupportEnabled(configuration, environment);
            options.AddPolicy(InvitePreviewPolicy,
                context => ClientPartition(context.Connection.RemoteIpAddress, InvitePreviewPermitLimit, testSupport));
            options.AddPolicy(InviteSignupPolicy,
                context => ClientPartition(context.Connection.RemoteIpAddress, InviteSignupPermitLimit, testSupport));
        });
        return services;
    }

    public static bool IsTestSupportEnabled(IConfiguration configuration, IHostEnvironment environment)
        => !environment.IsProduction() && configuration.GetValue<bool>(TestSupportSettingKey);

    /// <summary>One fixed window per client address; none when test support is on.</summary>
    public static RateLimitPartition<string> ClientPartition(IPAddress? client, int permitLimit, bool testSupport) => testSupport
        ? RateLimitPartition.GetNoLimiter("test-support")
        : RateLimitPartition.GetFixedWindowLimiter(client?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = Window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });
}
