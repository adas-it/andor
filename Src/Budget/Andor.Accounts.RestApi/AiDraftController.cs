using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary>"Importar de PDF": the AI reads a bill/receipt and proposes a movement. Nothing is saved as a movement here.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/account/{accountId:guid}/financial-movement/ai-draft")]
public class AiDraftController(IAiDraftService drafts, ICurrentUserService currentUserService) : BaseController
{
    [HttpPost]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AiDraftService.MaxSizeBytes + 64 * 1024)]
    [ProducesResponseType(typeof(DefaultResponse<AiDraftOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromRoute] Guid accountId, IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        var document = new DocumentFile(buffer.ToArray(), file.ContentType ?? string.Empty, file.FileName);
        return Result(await drafts.CreateAsync(AccountId.Load(accountId), document, currentUserService.GetCurrentUser(), cancellationToken));
    }

    /// <summary>
    /// Saves a payslip read by the AI: the gross income (split in its items) and one expense per deduction ("Retido na
    /// fonte"), all or nothing; the file becomes the attachment of the first movement. Saving twice does nothing new.
    /// </summary>
    [HttpPost("{draftId:guid}/movements")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(DefaultResponse<Andor.Accounts.Contracts.FinancialMovements.Import.ImportResultOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<Andor.Accounts.Contracts.FinancialMovements.Import.ImportResultOutput>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SaveMovements([FromRoute] Guid accountId, [FromRoute] Guid draftId, [FromBody] AiDraftMovementsInput input,
        CancellationToken cancellationToken)
        => Result(await drafts.AddManyFromDraftAsync(AccountId.Load(accountId), draftId,
            input.Movements.Select(AccountFinancialMovementsController.DataOf).ToList(), currentUserService.GetCurrentUser(), cancellationToken,
            input.Movements.Select((m, i) => (m, i)).Where(x => x.m.RepeatMonthly == true).Select(x => x.i).ToHashSet()));

    /// <summary>The same draft with the rules of the account as they are now, leaving out the ones the person ignores this time.</summary>
    [HttpPost("{draftId:guid}/rebuild")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(DefaultResponse<AiDraftOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Rebuild([FromRoute] Guid accountId, [FromRoute] Guid draftId, [FromBody] AiDraftRebuildInput input,
        CancellationToken cancellationToken)
        => Result(await drafts.RebuildAsync(AccountId.Load(accountId), draftId, input.IgnoreRuleIds ?? [], cancellationToken));

    [HttpDelete("{draftId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Discard([FromRoute] Guid accountId, [FromRoute] Guid draftId, CancellationToken cancellationToken)
        => Result(await drafts.DiscardAsync(AccountId.Load(accountId), draftId, cancellationToken));

    [HttpGet("status")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AiStatusOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Status([FromRoute] Guid accountId, CancellationToken cancellationToken)
        => Result(await drafts.StatusAsync(AccountId.Load(accountId), cancellationToken));
}
