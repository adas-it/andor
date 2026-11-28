namespace Andor.Identity.RestApi.Controllers;

using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Read-only view of the audit trail for the administration portal. The trail is append-only: there is no endpoint
/// to change or delete an entry.
/// </summary>
[ApiController]
[Route("v1/audit")]
[Authorize(Policy = AdministrationApi.Policy)]
public sealed class AuditController(AuditTrail audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DefaultResponse<AuditListResponse>>> List(
        [FromQuery] AuditListRequest request, CancellationToken cancellationToken)
    {
        var page = await audit.ListAsync(
            new AuditFilter(request.Category, request.Outcome, request.Search, request.From, request.To, request.Page, request.PageSize),
            cancellationToken);

        var items = page.Items
            .Select(entry => new AuditEntryResponse(
                entry.Id, DateTime.SpecifyKind(entry.OccurredAt, DateTimeKind.Utc), entry.Category, entry.Action, entry.Outcome,
                entry.ActorId, entry.ActorName, entry.TargetType, entry.TargetId, entry.TargetName, entry.Details))
            .ToArray();

        return Ok(AdministrationApi.Envelope(new AuditListResponse(
            items, page.Total, page.Page, page.PageSize, AuditCategories.All, AuditOutcomes.All)));
    }
}
