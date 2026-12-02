using System.Net.Mime;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Contracts.Dashboard;
using Andor.Accounts.Contracts.FinancialMovements.Response;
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

/// <summary>Spec dashboard: the aggregated dashboard, "Marcar paga" and the bank amount of a card invoice.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public class DashboardController(IDashboardService dashboard, IMovementStatusService statuses, ICurrentUserService currentUserService)
    : BaseController
{
    /// <summary>
    /// Everything the dashboard shows for a month, in one call. <c>budget</c> is null without <c>Budgets.View</c>.
    /// <c>upcomingDays</c>: 7, 15 (default) or 30.
    /// </summary>
    [HttpGet("dashboard")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<DashboardOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] Guid accountId, CancellationToken cancellationToken, [FromQuery] int? year = null,
        [FromQuery] int? month = null, [FromQuery] int upcomingDays = 15)
    {
        var now = DateTime.UtcNow;
        var y = year is >= 2000 and <= 2100 ? year.Value : now.Year;
        var m = month is >= 1 and <= 12 ? month.Value : now.Month;
        return Result(await dashboard.GetAsync(AccountId.Load(accountId), y, m, upcomingDays, cancellationToken));
    }

    /// <summary>"Marcar paga": changes only the status (and the date, when given). Writes a history event.</summary>
    [HttpPatch("financial-movement/{id:guid}/status")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangeStatus([FromRoute] Guid accountId, [FromRoute] Guid id, [FromBody] ChangeMovementStatusInput input,
        CancellationToken cancellationToken)
        => Result(await statuses.ChangeAsync(AccountId.Load(accountId), id, input.Status, input.Date, currentUserService.GetCurrentUser(),
            cancellationToken));

    /// <summary>The invoice amount printed by the bank (0 or more); compared with the purchases recorded.</summary>
    [HttpPut("payment-method/{cardId:guid}/invoices/{year:int}/{month:int}/statement")]
    [Authorize(Policy = AccountOperations.PaymentMethodsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetStatement([FromRoute] Guid accountId, [FromRoute] Guid cardId, [FromRoute] int year, [FromRoute] int month,
        [FromBody] InvoiceStatementInput input, CancellationToken cancellationToken)
        => Result(await dashboard.SetStatementAsync(AccountId.Load(accountId), cardId, year, month, input.Amount, cancellationToken));
}
