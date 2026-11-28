using System.Security.Claims;
using Andor.Authorizations.Domain;
using Microsoft.AspNetCore.Http;

namespace Andor.Authorizations.Application;

internal class CurrentUserService(
    IHttpContextAccessor httpContextAccessor,
    IUserContextAccessor userContextAccessor) : ICurrentUserService
{
    // Must match Andor.Identity.Domain.IdentityGroups.ClaimType (ADR-0007).
    private const string GroupsClaim = "groups";
    private const string DefaultTenant = "TenantA";

    public ApplicationUser GetCurrentUser()
    {
        if (userContextAccessor.CurrentUser is not null)
        {
            return userContextAccessor.CurrentUser;
        }

        if (httpContextAccessor?.HttpContext is not null)
        {
            var user = httpContextAccessor.HttpContext.User;
            var userIdClaim = user?.FindFirst("sub")?.Value
                              ?? user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            // Without a valid subject the caller is anonymous. Never invent an id: a random id used to make
            // membership filters behave unpredictably instead of failing closed.
            if (user?.Identity?.IsAuthenticated != true || !Guid.TryParse(userIdClaim, out var userId) || userId == Guid.Empty)
            {
                return new ApplicationUser(Guid.Empty, "Anonymous", false, DefaultTenant);
            }

            var tenantId = user.FindFirst("tenant_id")?.Value
                           ?? user.FindFirst("organization")?.Value
                           ?? DefaultTenant;

            // Identity issues one "groups" value per group (ADR-0007). Older tokens only carry "role"; principals from
            // an external IdP get ClaimTypes.Role through ClaimsTransformer. Groups are global and never grant access
            // to a budget's data (ADR-0010); this is informational only.
            var groupName = user.FindFirst(GroupsClaim)?.Value
                            ?? user.FindFirst("role")?.Value
                            ?? user.FindFirst(ClaimTypes.Role)?.Value
                            ?? "Users";

            return new ApplicationUser(userId, groupName, true, tenantId);
        }

        return new ApplicationUser(Guid.Empty, "System", false, DefaultTenant);
    }
}
