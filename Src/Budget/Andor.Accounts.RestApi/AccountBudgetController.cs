using System.Net.Mime;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary>The yearly plan of an account: a planned amount per subcategory and month.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/budget")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public class AccountBudgetController(IAnnualBudgetService service, ICurrentUserService currentUserService) : BaseController
{
    /// <summary>The planned amounts of the year. Never saved: <c>version = 0</c> and no lines (200, not 404).</summary>
    [HttpGet("{year:int}")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AnnualBudgetOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Get([FromRoute] Guid accountId, [FromRoute] int year, CancellationToken cancellationToken)
        => Result(await service.GetAsync(AccountId.Load(accountId), year, cancellationToken));

    /// <summary>
    /// Replaces the whole year. A <c>version</c> other than the stored one answers 400 with the version-conflict code
    /// (16021), so the client can offer to reload.
    /// </summary>
    [HttpPut("{year:int}")]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AnnualBudgetOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Save(
        [FromRoute] Guid accountId,
        [FromRoute] int year,
        [FromBody] SaveAnnualBudgetInput input,
        CancellationToken cancellationToken)
        => Result(await service.SaveAsync(AccountId.Load(accountId), year, input, currentUserService.GetCurrentUser(),
            cancellationToken));
}
