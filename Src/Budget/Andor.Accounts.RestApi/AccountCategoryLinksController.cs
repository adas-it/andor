using System.Net.Mime;
using Andor.Accounts.Application.Planning;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authentication.Jwt;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary>Subcategory ↔ Asset / Goal ID-only links for the Budget Links tab (spec bens-metas-tarefas).</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/budget/links")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public sealed class AccountCategoryLinksController(ICategoryLinksService service) : BaseController
{
    [AllowMcpToken]
    [HttpGet]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<CategoryLinksOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Get(
        [FromRoute] Guid accountId,
        [FromQuery] int? year,
        [FromQuery] int? month,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return Result(await service.GetAsync(AccountId.Load(accountId), year ?? now.Year, month ?? now.Month, cancellationToken));
    }

    [HttpPut]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<CategoryLinksOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Save(
        [FromRoute] Guid accountId,
        [FromQuery] int? year,
        [FromQuery] int? month,
        [FromBody] SaveCategoryLinksInput input,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return Result(await service.SaveAsync(AccountId.Load(accountId), year ?? now.Year, month ?? now.Month, input, cancellationToken));
    }
}
