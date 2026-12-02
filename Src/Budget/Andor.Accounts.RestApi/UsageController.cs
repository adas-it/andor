using System.Net.Mime;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary>Spec plano-uso: the plan, limits and use of an account ("Plano e uso", limit notices) and its largest files.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public class UsageController(IUsageService usage) : BaseController
{
    [HttpGet("usage")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountUsageOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] Guid accountId, CancellationToken cancellationToken)
        => Result(await usage.GetAsync(accountId, cancellationToken));

    /// <summary>"Ver maiores arquivos": the largest attachments of the account (default 20).</summary>
    [HttpGet("attachments/largest")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<LargestAttachmentOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Largest([FromRoute] Guid accountId, CancellationToken cancellationToken, [FromQuery] int take = 20)
        => Result(await usage.LargestAttachmentsAsync(accountId, take, cancellationToken));
}
