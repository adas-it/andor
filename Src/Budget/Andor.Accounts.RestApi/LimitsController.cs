using System.Net.Mime;
using Andor.Accounts.Application.Entitlements;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary><c>Reason</c>: ai_limit | storage_limit | history_limit | other.</summary>
public record UpgradeRequestInput(string? Reason, string? PlanCode);

/// <summary>Spec avisos-limite: "Pedir para {responsável}" and the data export (portability).</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public class LimitsController(IUpgradeRequestService upgrades, IAccountExportService exports, ICurrentUserService currentUser)
    : BaseController
{
    /// <summary>Any member but the billing owner. Asking again within 7 days answers <c>alreadyRequested: true</c>.</summary>
    [HttpPost("upgrade-requests")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<UpgradeRequestOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RequestUpgrade([FromRoute] Guid accountId, [FromBody] UpgradeRequestInput input,
        CancellationToken cancellationToken)
        => Result(await upgrades.RequestAsync(accountId, input.Reason, input.PlanCode, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>
    /// Every movement (including the ones out of the plan's history), categories and budgets as .xlsx. Free; one per account
    /// every 10 minutes. Answers the download link of this API, valid 15 minutes.
    /// </summary>
    [HttpPost("export")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountExportOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Export([FromRoute] Guid accountId, CancellationToken cancellationToken)
        => Result(await exports.ExportAsync(accountId, cancellationToken));

    [HttpGet("export/{exportId:guid}")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download([FromRoute] Guid accountId, [FromRoute] Guid exportId, CancellationToken cancellationToken)
        => await exports.OpenAsync(accountId, exportId, cancellationToken) is { } file
            ? File(file.Content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.FileName)
            : NotFound();
}
