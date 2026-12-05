namespace Andor.Identity.RestApi.Controllers;

using System.Threading.RateLimiting;
using Andor.Foundation.Api;
using Andor.Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

/// <summary>
/// First password of a self-service account (signup in Kenobi). The browser sends the one-time ticket it received from
/// Onboarding's verify step; the password never passes through any other service. The request body must never be
/// logged: this controller logs nothing about it and the route is excluded from request telemetry.
/// </summary>
[ApiController]
[Route(Route)]
[AllowAnonymous]
[EnableRateLimiting(InitialPasswordRateLimits.IpPolicy)]
public sealed class InitialPasswordController(AccountService accounts, InitialPasswordUserLimiter userLimiter) : ControllerBase
{
    public const string Route = "api/account/initial-password";

    [HttpPost]
    [RequestSizeLimit(8_192)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SetInitialPassword(
        [FromBody] InitialPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Response.Headers.CacheControl = "no-store";

        if (request.UserId == Guid.Empty)
            return BadRequest(new InitialPasswordError(InitialPasswordError.InvalidTicket));

        using var lease = userLimiter.Acquire(request.UserId);
        if (!lease.IsAcquired)
            return StatusCode(StatusCodes.Status429TooManyRequests, new InitialPasswordError(InitialPasswordError.TooManyAttempts));

        var result = await accounts.SetInitialPasswordAsync(request.UserId, request.Ticket, request.Password, cancellationToken);
        return result.Outcome switch
        {
            InitialPasswordOutcome.Succeeded => NoContent(),
            InitialPasswordOutcome.ProvisioningPending => Conflict(new InitialPasswordError(InitialPasswordError.ProvisioningPending)),
            InitialPasswordOutcome.WeakPassword => BadRequest(new InitialPasswordError(InitialPasswordError.WeakPassword, result.Errors)),
            _ => BadRequest(new InitialPasswordError(InitialPasswordError.InvalidTicket)),
        };
    }
}

public sealed record InitialPasswordRequest(Guid UserId, string? Ticket, string? Password);

public sealed record InitialPasswordError(string Error, IReadOnlyList<string>? Details = null)
{
    public const string ProvisioningPending = "provisioning_pending";
    public const string InvalidTicket = "invalid_ticket";
    public const string WeakPassword = "weak_password";
    public const string TooManyAttempts = "too_many_attempts";
}

/// <summary>Limits of <see cref="InitialPasswordController"/>: 10 attempts per 15 minutes, per client IP and per user id.</summary>
public static class InitialPasswordRateLimits
{
    public const string IpPolicy = "initial-password-ip";
    public const int PermitLimit = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    public static FixedWindowRateLimiterOptions Options() => new()
    {
        PermitLimit = PermitLimit,
        Window = Window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    /// <summary>
    /// Registers both limits. When test support is on (local e2e runs only, see <see cref="TestSupportAttribute.IsEnabled"/>,
    /// never in Production) the suite signs up many users from one IP, so the per-IP window is lifted; the per-user
    /// limit still applies.
    /// </summary>
    public static IServiceCollection AddInitialPasswordRateLimits(this IServiceCollection services)
    {
        services.AddSingleton<InitialPasswordUserLimiter>();
        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
        services.AddOptions<RateLimiterOptions>().Configure<IConfiguration, IHostEnvironment>((options, configuration, environment) =>
        {
            var testSupport = TestSupportAttribute.IsEnabled(configuration, environment);
            options.AddPolicy(IpPolicy, context => IpPartition(context.Connection.RemoteIpAddress?.ToString(), testSupport));
        });
        return services;
    }

    public static RateLimitPartition<string> IpPartition(string? clientIp, bool testSupport) => testSupport
        ? RateLimitPartition.GetNoLimiter("test-support")
        : RateLimitPartition.GetFixedWindowLimiter(clientIp ?? "unknown", _ => Options());
}

/// <summary>The per-user half of the limit; the user id is only known once the body is bound, so it is applied in the action.</summary>
public sealed class InitialPasswordUserLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(
        userId => RateLimitPartition.GetFixedWindowLimiter(userId, _ => InitialPasswordRateLimits.Options()));

    public RateLimitLease Acquire(Guid userId) => _limiter.AttemptAcquire(userId);

    public void Dispose() => _limiter.Dispose();
}
