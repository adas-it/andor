using System.Net.Mime;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.Planning;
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

/// <summary>Called by Assets with the person's token, before and after the AI reads a broker file.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = AccountOperations.BudgetsEdit)]
[Route("v{version:apiVersion}/account/{accountId:guid}/planning/ai-usage")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class PlanningAiController(IPlanningAiUsageService usage, ICurrentUserService currentUser) : BaseController
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PlanningAiBalanceOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Balance([FromRoute] Guid accountId, CancellationToken cancellationToken)
        => Result(await usage.BalanceAsync(AccountId.Load(accountId), cancellationToken));

    [HttpPost]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Record([FromRoute] Guid accountId, [FromBody] PlanningAiUsageInput input, CancellationToken cancellationToken)
        => Result(await usage.RecordAsync(AccountId.Load(accountId), input, currentUser.GetCurrentUser(), cancellationToken));
}
