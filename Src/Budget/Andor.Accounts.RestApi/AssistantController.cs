using System.Net.Mime;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain;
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
/// Larito's chat (docs/docs/domains/assistant.md): questions about this account, answered from tools bound to it, the
/// documents read for them and the rules the account keeps. Anyone who can see the movements can ask.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/assistant")]
[Produces(MediaTypeNames.Application.Json)]
public class AssistantController(IAssistantService assistant, IDocumentReadingsService readings, IDocumentRulesService rules,
    ICurrentUserService currentUser) : BaseController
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
    /// <c>unavailable</c>, <c>not_configured</c> or <c>no_credits</c>. 429 past the per-user limit.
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

    /// <summary>
    /// Reads a document once (PDF, JPEG, PNG or WEBP of up to 10 pages) and keeps what it says for 30 days, private to the
    /// caller. The questions then carry the reading, not the file; the same file again is not read again.
    /// </summary>
    [HttpPost("documents")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [EnableRateLimiting(AssistantRateLimits.Policy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AiDraftService.MaxSizeBytes + 64 * 1024)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<DocumentReadingOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ReadDocument([FromRoute] Guid accountId, IFormFile file, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(await readings.ReadAsync(AccountId.Load(accountId), currentUser.GetCurrentUser(), await FileOfAsync(file, cancellationToken),
            cancellationToken));
    }

    /// <summary>Reads the same file again for one detail its reading does not have, and adds it to the reading.</summary>
    [HttpPost("documents/{readingId:guid}/details")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [EnableRateLimiting(AssistantRateLimits.Policy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AiDraftService.MaxSizeBytes + 64 * 1024)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<DocumentReadingOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ReadDetail([FromRoute] Guid accountId, [FromRoute] Guid readingId, IFormFile file, [FromForm] string question,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(await readings.ReadDetailAsync(AccountId.Load(accountId), currentUser.GetCurrentUser(), readingId,
            await FileOfAsync(file, cancellationToken), question, cancellationToken));
    }

    private static async Task<DocumentFile> FileOfAsync(IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        return new DocumentFile(buffer.ToArray(), file.ContentType ?? string.Empty, file.FileName);
    }

    /// <summary>The movements Larito last proposed from the document, without the rules the person ignores this time.</summary>
    [HttpPost("documents/{readingId:guid}/proposal")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<MovementProposalOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ProposeAgain([FromRoute] Guid accountId, [FromRoute] Guid readingId, [FromBody] MovementProposalInput input,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(await readings.ProposeAgainAsync(AccountId.Load(accountId), currentUser.GetCurrentUser().UserId, readingId,
            input.IgnoreRuleIds ?? [], cancellationToken));
    }

    /// <summary>
    /// Saves the proposal the person confirmed, all or nothing. Confirming it again gives the same movements. The app then
    /// attaches the file to the first one.
    /// </summary>
    [HttpPost("documents/{readingId:guid}/movements")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ImportResultOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<ImportResultOutput>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Confirm([FromRoute] Guid accountId, [FromRoute] Guid readingId, [FromBody] ConfirmMovementProposalInput input,
        CancellationToken cancellationToken)
        => Result(await readings.ConfirmAsync(AccountId.Load(accountId), currentUser.GetCurrentUser(), readingId, input.ProposalId, cancellationToken));

    /// <summary>"Memória do Larito": the rules of the account about its documents, shared by its members.</summary>
    [HttpGet("rules")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<DocumentRuleOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Rules([FromRoute] Guid accountId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Result(ApplicationResult<IReadOnlyList<DocumentRuleOutput>?>.Success()
            .SetData(await rules.ListAsync(AccountId.Load(accountId), cancellationToken)));
    }

    /// <summary>Keeps a rule; one about the same matter of the same supplier is replaced.</summary>
    [HttpPost("rules")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<DocumentRuleOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SaveRule([FromRoute] Guid accountId, [FromBody] DocumentRuleInput input, CancellationToken cancellationToken)
        => Result(await rules.SaveAsync(AccountId.Load(accountId), currentUser.GetCurrentUser().UserId, input, cancellationToken));

    [HttpPut("rules/{ruleId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<DocumentRuleOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateRule([FromRoute] Guid accountId, [FromRoute] Guid ruleId, [FromBody] DocumentRuleInput input,
        CancellationToken cancellationToken)
        => Result(await rules.UpdateAsync(AccountId.Load(accountId), ruleId, input, cancellationToken));

    [HttpDelete("rules/{ruleId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteRule([FromRoute] Guid accountId, [FromRoute] Guid ruleId, CancellationToken cancellationToken)
        => await rules.DeleteAsync(AccountId.Load(accountId), ruleId, cancellationToken) ? NoContent() : NotFound();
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
