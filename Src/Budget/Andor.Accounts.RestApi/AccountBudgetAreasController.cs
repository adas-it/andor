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

/// <summary>
/// Metas por área (spec metas-por-area): how the income should be split among areas of spending subcategories, compared
/// with the planned and realized amounts of a year.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/budget-areas")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public class AccountBudgetAreasController(IBudgetAreasService service, ICurrentUserService currentUserService) : BaseController
{
    /// <summary>The areas with the totals of <paramref name="year"/> (default: the current one). Needs to see budget and movements.</summary>
    [HttpGet]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BudgetAreasOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Get([FromRoute] Guid accountId, [FromQuery] int? year, CancellationToken cancellationToken)
        => Result(await service.GetAsync(AccountId.Load(accountId), year ?? DateTime.UtcNow.Year, cancellationToken));

    /// <summary>Replaces every area. 400 when the percents do not add up to 100 or a subcategory is in two areas.</summary>
    [HttpPut]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BudgetAreasOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Save([FromRoute] Guid accountId, [FromQuery] int? year, [FromBody] SaveBudgetAreasInput input,
        CancellationToken cancellationToken)
        => Result(await service.SaveAsync(AccountId.Load(accountId), year ?? DateTime.UtcNow.Year, input,
            currentUserService.GetCurrentUser(), cancellationToken));

    /// <summary>Back to the default areas (30% investments, 5% education, 10% personal, 55% day to day).</summary>
    [HttpPost("reset")]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BudgetAreasOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Reset([FromRoute] Guid accountId, [FromQuery] int? year, CancellationToken cancellationToken)
        => Result(await service.ResetAsync(AccountId.Load(accountId), year ?? DateTime.UtcNow.Year,
            currentUserService.GetCurrentUser(), cancellationToken));
}
