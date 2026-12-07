using System.Threading.RateLimiting;
using Andor.Foundation.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Andor.Identity.RestApi.Controllers;

/// <summary>
/// Limit of the password and second factor attempts per client IP, on top of the lockout per account: it bounds the
/// guesses sent in parallel and the ones spread over many accounts.
/// </summary>
public static class SignInRateLimits
{
    public const string IpPolicy = "sign-in-ip";
    public const int PermitLimit = 30;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    public static FixedWindowRateLimiterOptions Options() => new()
    {
        PermitLimit = PermitLimit,
        Window = Window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    /// <summary>No window with test support (local e2e runs) or without a client address (in-process hosts).</summary>
    public static RateLimitPartition<string> IpPartition(string? clientIp, bool testSupport) => testSupport || clientIp is null
        ? RateLimitPartition.GetNoLimiter("unlimited")
        : RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => Options());

    public static IServiceCollection AddSignInRateLimits(this IServiceCollection services)
    {
        services.AddSingleton<SignInIpLimiter>();
        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
        services.AddOptions<RateLimiterOptions>().Configure<IConfiguration, IHostEnvironment>((options, configuration, environment) =>
        {
            var testSupport = TestSupportAttribute.IsEnabled(configuration, environment);
            options.AddPolicy(IpPolicy, context => IpPartition(context.Connection.RemoteIpAddress?.ToString(), testSupport));
        });
        return services;
    }
}

/// <summary>The same limit for the password grant, which shares its endpoint with the grants that are not guesses.</summary>
public sealed class SignInIpLimiter(IConfiguration configuration, IHostEnvironment environment) : IDisposable
{
    private readonly PartitionedRateLimiter<HttpContext> _limiter = PartitionedRateLimiter.Create<HttpContext, string>(
        context => SignInRateLimits.IpPartition(context.Connection.RemoteIpAddress?.ToString(),
            TestSupportAttribute.IsEnabled(configuration, environment)));

    public bool TryAcquire(HttpContext context)
    {
        using var lease = _limiter.AttemptAcquire(context);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
