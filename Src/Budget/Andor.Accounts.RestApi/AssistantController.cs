using System.Net.Mime;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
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

    /// <summary>The caller's last sessions in this account (private to them).</summary>
    [HttpGet("sessions")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<AssistantSessionSummaryOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Sessions([FromRoute] Guid accountId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(ApplicationResult<IReadOnlyList<AssistantSessionSummaryOutput>?>.Success()
            .SetData(await assistant.SessionsAsync(AccountId.Load(accountId), cancellationToken)));
    }

    /// <summary>One session with its messages.</summary>
    [HttpGet("sessions/{sessionId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssistantSessionOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Session([FromRoute] Guid accountId, [FromRoute] Guid sessionId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(ApplicationResult<AssistantSessionOutput?>.Success()
            .SetData(await assistant.SessionAsync(AccountId.Load(accountId), sessionId, cancellationToken)), treatEmptyAsNotFound: true);
    }

    /// <summary>Deletes one of the caller's sessions.</summary>
    [HttpDelete("sessions/{sessionId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteSession([FromRoute] Guid accountId, [FromRoute] Guid sessionId, CancellationToken cancellationToken)
        => await assistant.DeleteSessionAsync(AccountId.Load(accountId), sessionId, cancellationToken) ? NoContent() : NotFound();

    /// <summary>
    /// The question, alone or in a session (the server keeps the conversation). Answers <c>ok</c> with the reply and the session it was saved in, <c>off_topic</c>,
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
        return Result(await assistant.AskAsync(AccountId.Load(accountId), input, null, cancellationToken));
    }

    /// <summary>
    /// The same question with the waiting file, for Larito to read it (PDF, JPEG or PNG; of any other the name is used). The
    /// file goes to the AI with this question and is not kept: attaching it is still the upload of the movement.
    /// </summary>
    [HttpPost("messages/with-file")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [EnableRateLimiting(AssistantRateLimits.Policy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(FinancialMovementAttachment.MaxSizeBytes + 64 * 1024)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssistantReplyOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> AskWithFile([FromRoute] Guid accountId, IFormFile file, [FromForm] string? fileId,
        [FromForm] string? text, [FromForm] Guid? sessionId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        var input = new AssistantAskInput(sessionId, text, new AssistantAttachmentInput(fileId, file.FileName, file.ContentType, file.Length));
        return Result(await assistant.AskAsync(AccountId.Load(accountId), input, buffer.ToArray(), cancellationToken));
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
