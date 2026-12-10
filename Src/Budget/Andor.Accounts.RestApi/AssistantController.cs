using System.Net.Mime;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain.Permissions;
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
using Microsoft.Extensions.Options;

namespace Andor.Accounts.RestApi;

/// <summary>
/// Larito's chat (docs/docs/domains/assistant.md): questions about this account, answered from read-only tools bound to
/// it. Anyone who can see the movements can ask.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/assistant")]
[Produces(MediaTypeNames.Application.Json)]
public class AssistantController(IAssistantService assistant) : BaseController
{
    /// <summary>Whether Larito can answer (the AI key is configured).</summary>
    [HttpGet("status")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssistantStatusOutput>), StatusCodes.Status200OK)]
    public IActionResult Status([FromRoute] Guid accountId) => Result(ApplicationResult<AssistantStatusOutput?>.Success().SetData(assistant.Status()));

    /// <summary>
    /// The conversation so far, ending with the question. Answers <c>ok</c> with the reply, <c>off_topic</c>,
    /// <c>unavailable</c> or <c>not_configured</c>. 429 past the per-user limit.
    /// </summary>
    [HttpPost("messages")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [EnableRateLimiting(AssistantRateLimits.Policy)]
    [Consumes(MediaTypeNames.Application.Json)]
    [RequestSizeLimit(200_000)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssistantReplyOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Ask([FromRoute] Guid accountId, [FromBody] AssistantAskInput input, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(await assistant.AskAsync(AccountId.Load(accountId), input, cancellationToken));
    }
}

/// <summary>Questions per user in a window (all accounts together): each one calls a paid model.</summary>
public static class AssistantRateLimits
{
    public const string Policy = "assistant-per-user";

    public static IServiceCollection AddAssistantRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
        services.AddOptions<Microsoft.AspNetCore.RateLimiting.RateLimiterOptions>()
            .Configure<IConfiguration, IHostEnvironment, IOptions<AssistantOptions>>((options, configuration, environment, assistant) =>
            {
                var testSupport = TestSupportAttribute.IsEnabled(configuration, environment);
                var limits = assistant.Value;
                options.AddPolicy(Policy, context => testSupport
                    ? RateLimitPartition.GetNoLimiter("test-support")
                    : RateLimitPartition.GetFixedWindowLimiter(UserOf(context.User), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(limits.RatePermitLimit, 1),
                        Window = TimeSpan.FromMinutes(Math.Max(limits.RateWindowMinutes, 1)),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    }));
            });
        return services;
    }

    private static string UserOf(ClaimsPrincipal user)
        => user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous";
}
