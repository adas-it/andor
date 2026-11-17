using Andor.Identity.Application;
using Andor.Identity.Domain;
namespace Andor.Identity.RestApi.Controllers;

using System.Collections.Immutable;
using System.Text.Json;
using Andor.Identity.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

/// <summary>Read-only view of the OpenIddict client registrations for the administration portal.</summary>
[ApiController]
[Route("v1/client-applications")]
[Authorize(Policy = AdministrationApi.Policy)]
public sealed class ClientApplicationsController(IOpenIddictApplicationManager applications) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DefaultResponse<ClientApplicationsResponse>>> List(CancellationToken cancellationToken)
    {
        var items = new List<ClientApplicationResponse>();
        await foreach (var application in applications.ListAsync(count: null, offset: null, cancellationToken))
        {
            var permissions = await applications.GetPermissionsAsync(application, cancellationToken);
            var requirements = await applications.GetRequirementsAsync(application, cancellationToken);
            var properties = await applications.GetPropertiesAsync(application, cancellationToken);
            var clientId = await applications.GetClientIdAsync(application, cancellationToken) ?? string.Empty;

            items.Add(new ClientApplicationResponse(
                clientId,
                await applications.GetDisplayNameAsync(application, cancellationToken) ?? clientId,
                await applications.GetClientTypeAsync(application, cancellationToken) ?? ClientTypes.Public,
                await applications.GetApplicationTypeAsync(application, cancellationToken),
                WithPrefix(permissions, Permissions.Prefixes.GrantType),
                WithPrefix(permissions, Permissions.Prefixes.Scope),
                (await applications.GetRedirectUrisAsync(application, cancellationToken)).Order(StringComparer.Ordinal).ToArray(),
                (await applications.GetPostLogoutRedirectUrisAsync(application, cancellationToken)).Order(StringComparer.Ordinal).ToArray(),
                properties.TryGetValue("audience", out var audience) && audience.ValueKind == JsonValueKind.String
                    ? audience.GetString()
                    : null,
                requirements.Contains(Requirements.Features.ProofKeyForCodeExchange)));
        }

        var response = new ClientApplicationsResponse(
            items.OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray());
        return Ok(AdministrationApi.Envelope(response));
    }

    private static string[] WithPrefix(ImmutableArray<string> permissions, string prefix)
        => permissions
            .Where(permission => permission.StartsWith(prefix, StringComparison.Ordinal))
            .Select(permission => permission[prefix.Length..])
            .Order(StringComparer.Ordinal)
            .ToArray();
}
