using System.Net.Mime;
using Andor.Authorizations.Domain;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Communications.RestApi;

/// <summary>
/// Administration of notification types, their per-channel templates (default and seasonal
/// variants) and the selection rules that decide when a variant applies.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = CommunicationPolicies.Admin)]
[Route("v{version:apiVersion}/notification-types")]
[Produces(MediaTypeNames.Application.Json)]
public class NotificationTypesController(
    INotificationTypeCommandsService commandsService,
    INotificationTypeQueriesService queriesService,
    INotificationTestSendService testSendService,
    ICurrentUserService currentUserService) : BaseController
{
    /// <summary>Optional display name of the admin making the change, forwarded by the back-office.</summary>
    public const string ChangedByHeader = "X-Changed-By";

    private string? ChangedBy
    {
        get
        {
            // The back-office URL-escapes the display name so any character survives a header.
            if (!Request.Headers.TryGetValue(ChangedByHeader, out var value) || value.Count == 0)
            {
                return null;
            }

            try { return Uri.UnescapeDataString(value.ToString()); }
            catch (UriFormatException) { return value.ToString(); }
        }
    }

    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<NotificationTypeSummaryOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
        => Result(await queriesService.ListAsync(cancellationToken));

    [HttpGet("channels")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<NotificationChannelOutput>>), StatusCodes.Status200OK)]
    public IActionResult GetChannels()
        => Result(ApplicationResult<IReadOnlyList<NotificationChannelOutput>?>.Success(Data: queriesService.GetChannels()));

    [HttpGet("categories")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<NotificationChannelOutput>>), StatusCodes.Status200OK)]
    public IActionResult GetCategories()
        => Result(ApplicationResult<IReadOnlyList<NotificationChannelOutput>?>.Success(Data: queriesService.GetCategories()));

    [HttpGet("{id:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAsync(Guid id, CancellationToken cancellationToken)
        => Result(await queriesService.GetAsync(id, cancellationToken));

    [HttpPost]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateAsync([FromBody] CreateNotificationTypeInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.CreateAsync(input, currentUserService.GetCurrentUser(), cancellationToken));

    [HttpPut("{id:guid}")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAsync(Guid id, [FromBody] UpdateNotificationTypeInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.UpdateAsync(id, input, currentUserService.GetCurrentUser(), cancellationToken));

    [HttpPost("{id:guid}/templates")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddTemplateAsync(Guid id, [FromBody] NotificationTemplateInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.AddTemplateAsync(id, input, currentUserService.GetCurrentUser(), cancellationToken));

    [HttpPut("{id:guid}/templates/{templateId:guid}")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateTemplateAsync(Guid id, Guid templateId,
        [FromBody] UpdateNotificationTemplateInput input, CancellationToken cancellationToken)
        => Result(await commandsService.UpdateTemplateAsync(id, templateId, input,
            currentUserService.GetCurrentUser(), cancellationToken));

    [HttpDelete("{id:guid}/templates/{templateId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveTemplateAsync(Guid id, Guid templateId, CancellationToken cancellationToken)
        => Result(await commandsService.RemoveTemplateAsync(id, templateId,
            currentUserService.GetCurrentUser(), cancellationToken));

    [HttpPost("{id:guid}/selection-rules")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddSelectionRuleAsync(Guid id, [FromBody] TemplateSelectionRuleInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.AddSelectionRuleAsync(id, input,
            currentUserService.GetCurrentUser(), cancellationToken));

    [HttpPut("{id:guid}/selection-rules/{ruleId:guid}")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateSelectionRuleAsync(Guid id, Guid ruleId,
        [FromBody] TemplateSelectionRuleInput input, CancellationToken cancellationToken)
        => Result(await commandsService.UpdateSelectionRuleAsync(id, ruleId, input,
            currentUserService.GetCurrentUser(), cancellationToken));

    [HttpDelete("{id:guid}/selection-rules/{ruleId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveSelectionRuleAsync(Guid id, Guid ruleId, CancellationToken cancellationToken)
        => Result(await commandsService.RemoveSelectionRuleAsync(id, ruleId,
            currentUserService.GetCurrentUser(), cancellationToken));

    /// <summary>The editor view: working copy (draft or published), version and last-changed info.</summary>
    [HttpGet("{id:guid}/editor")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeEditorOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEditorAsync(Guid id, CancellationToken cancellationToken)
        => Result(await queriesService.GetEditorAsync(id, cancellationToken));

    [HttpPut("{id:guid}/draft")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeEditorOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SaveDraftAsync(Guid id, [FromBody] SaveDraftInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.SaveDraftAsync(id, input, ChangedBy,
            currentUserService.GetCurrentUser(), cancellationToken));

    [HttpDelete("{id:guid}/draft")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeEditorOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DiscardDraftAsync(Guid id, CancellationToken cancellationToken)
        => Result(await commandsService.DiscardDraftAsync(id, ChangedBy,
            currentUserService.GetCurrentUser(), cancellationToken));

    [HttpPost("{id:guid}/publish")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationTypeEditorOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> PublishAsync(Guid id, CancellationToken cancellationToken)
        => Result(await commandsService.PublishAsync(id, ChangedBy,
            currentUserService.GetCurrentUser(), cancellationToken));

    [HttpPost("{id:guid}/test-send")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<TestSendOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> TestSendAsync(Guid id, [FromBody] TestSendInput input,
        CancellationToken cancellationToken)
        => Result(await testSendService.SendAsync(id, input, ChangedBy,
            currentUserService.GetCurrentUser().UserId, cancellationToken));
}
