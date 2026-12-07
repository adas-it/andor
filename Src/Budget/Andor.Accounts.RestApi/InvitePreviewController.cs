using System.Net.Mime;
using System.Threading.RateLimiting;
using Andor.Accounts.Application.Invites;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Andor.Accounts.RestApi;

/// <summary>
/// The public invite page (<c>/convite?token=</c>, Epic #278) opens the invite by the secret token of its e-mail link,
/// before any login. Also how Onboarding checks the token before a sign-up from the invite. Anonymous; limited per client
/// at the edge and by a global cap here (<see cref="InviteRateLimits"/>). The token is never logged: it comes in the body and this controller logs nothing.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("v{version:apiVersion}/invites")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
[EnableRateLimiting(InviteRateLimits.PreviewPolicy)]
public class InvitePreviewController(IInviteService inviteService) : BaseController
{
    [HttpPost("preview")]
    [RequestSizeLimit(4_096)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<InvitePreviewOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Preview([FromBody] InvitePreviewInput input, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(await inviteService.PreviewAsync(input?.Token, cancellationToken));
    }
}

/// <summary>
/// Limit of <see cref="InvitePreviewController"/>: one fixed window for all callers. The per-client limit is at the edge
/// (the reverse proxy, which sees the client IP); behind it every caller has the proxy's address, so this is only a cap
/// against abuse and overload of whoever calls the service directly. The token has 256 bits: no limit is needed to stop
/// guessing it.
/// </summary>
public static class InviteRateLimits
{
    public const string PreviewPolicy = "invite-preview-global";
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
    public static IServiceCollection AddInviteRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
        services.AddOptions<RateLimiterOptions>().Configure<IConfiguration, IHostEnvironment>((options, configuration, environment) =>
        {
            var testSupport = TestSupportAttribute.IsEnabled(configuration, environment);
            options.AddPolicy(PreviewPolicy, _ => GlobalPartition(testSupport));
        });
        return services;
    }

    public static RateLimitPartition<string> GlobalPartition(bool testSupport) => testSupport
        ? RateLimitPartition.GetNoLimiter("test-support")
        : RateLimitPartition.GetFixedWindowLimiter("all", _ => Options());
}
