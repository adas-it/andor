using System.Net.Mime;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Chat.RestApi;

/// <summary>
/// Chat of an account (spec chat-conta §2.1). Membership and the role permissions <c>chat.view</c>/<c>chat.write</c> are
/// checked by Accounts (with the caller's token) inside the service; no access answers 403.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public class ChatController(IChatService chat) : BaseController
{
    [HttpGet("messages")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatMessagesOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> General([FromRoute] Guid accountId, CancellationToken cancellationToken, [FromQuery] Guid? before = null,
        [FromQuery] int take = 50)
        => Answer(await chat.GeneralAsync(accountId, before, take, cancellationToken));

    [HttpPost("messages")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatMessageOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Post([FromRoute] Guid accountId, [FromBody] PostMessageInput input, CancellationToken cancellationToken)
        => Answer(await chat.PostAsync(accountId, input, cancellationToken));

    [HttpPatch("messages/{messageId:guid}")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatMessageOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Edit([FromRoute] Guid accountId, [FromRoute] Guid messageId, [FromBody] EditMessageInput input,
        CancellationToken cancellationToken)
        => Answer(await chat.EditAsync(accountId, messageId, input.Text, cancellationToken));

    [HttpDelete("messages/{messageId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatMessageOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete([FromRoute] Guid accountId, [FromRoute] Guid messageId, CancellationToken cancellationToken)
        => Answer(await chat.DeleteAsync(accountId, messageId, cancellationToken));

    /// <summary><c>status</c>: open | resolved | all (default). Open first, then by last message.</summary>
    [HttpGet("topics")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<ChatTopicListItemOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Topics([FromRoute] Guid accountId, CancellationToken cancellationToken, [FromQuery] string? status = "all")
        => Answer(await chat.TopicsAsync(accountId, status, cancellationToken));

    [HttpGet("topics/{topicId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatTopicOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Topic([FromRoute] Guid accountId, [FromRoute] Guid topicId, CancellationToken cancellationToken)
        => Answer(await chat.TopicAsync(accountId, topicId, cancellationToken));

    [HttpPost("topics/{topicId:guid}/messages")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatMessageOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reply([FromRoute] Guid accountId, [FromRoute] Guid topicId, [FromBody] PostMessageInput input,
        CancellationToken cancellationToken)
        => Answer(await chat.ReplyAsync(accountId, topicId, input, cancellationToken));

    [HttpPost("topics/{topicId:guid}/resolve")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatTopicRefOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Resolve([FromRoute] Guid accountId, [FromRoute] Guid topicId, CancellationToken cancellationToken)
        => Answer(await chat.ResolveAsync(accountId, topicId, true, cancellationToken));

    [HttpPost("topics/{topicId:guid}/reopen")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatTopicRefOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reopen([FromRoute] Guid accountId, [FromRoute] Guid topicId, CancellationToken cancellationToken)
        => Answer(await chat.ResolveAsync(accountId, topicId, false, cancellationToken));

    [HttpPost("topics/{topicId:guid}/dismiss-archive")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatTopicRefOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DismissArchive([FromRoute] Guid accountId, [FromRoute] Guid topicId, CancellationToken cancellationToken)
        => Answer(await chat.DismissArchiveOfferAsync(accountId, topicId, cancellationToken));

    [HttpGet("subjects/{subjectType}/{subjectId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatTopicOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SubjectTopic([FromRoute] Guid accountId, [FromRoute] string subjectType, [FromRoute] Guid subjectId,
        CancellationToken cancellationToken)
    {
        var result = await chat.SubjectTopicAsync(accountId, subjectType, subjectId, cancellationToken);
        if (result.IsSuccess && result.Data is null)
        {
            return Ok(new DefaultResponse<ChatTopicOutput?> { Data = null });
        }

        return Answer(result);
    }

    [HttpPost("subjects/{subjectType}/{subjectId:guid}/messages")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatMessageOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PostSubjectMessage([FromRoute] Guid accountId, [FromRoute] string subjectType, [FromRoute] Guid subjectId,
        [FromBody] PostMessageInput input, CancellationToken cancellationToken)
        => Answer(await chat.PostSubjectMessageAsync(accountId, subjectType, subjectId, input, cancellationToken));

    [HttpPost("read")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatUnreadOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Read([FromRoute] Guid accountId, [FromBody] ReadInput input, CancellationToken cancellationToken)
        => Answer(await chat.ReadAsync(accountId, input, cancellationToken));

    [HttpGet("unread")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatUnreadOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Unread([FromRoute] Guid accountId, CancellationToken cancellationToken)
        => Answer(await chat.UnreadAsync(accountId, cancellationToken));

    /// <summary>Recent movements of the account to link (last 60 days, by name). Passed through from Accounts.</summary>
    [HttpGet("movement-picker")]
    [MapToApiVersion("1.0")]
    public async Task<IActionResult> Picker([FromRoute] Guid accountId, CancellationToken cancellationToken, [FromQuery] string? q = null)
        => Answer(await chat.PickerAsync(accountId, q, cancellationToken));

    private IActionResult Answer<T>(ApplicationResult<T> result) where T : class?
    {
        if (result.Errors.Any(e => e.Code.Value == ChatErrors.Forbidden))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new DefaultResponse<object> { Errors = { result.Errors.First() } });
        }

        if (result.Errors.Any(e => e.Code.Value == ChatErrors.RateLimited))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new DefaultResponse<object> { Errors = { result.Errors.First() } });
        }

        return Result(result);
    }
}
