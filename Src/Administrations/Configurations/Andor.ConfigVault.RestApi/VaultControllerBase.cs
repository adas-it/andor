using System.Diagnostics;
using System.Security.Claims;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.ConfigVault.RestApi;

/// <summary>
/// <see cref="BaseController"/> plus the vault's status mapping: 403/404/409 instead of a blanket 400, so the portal
/// can tell "reload" (409) from "invalid input" (400). Responses are never cached.
/// </summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public abstract class VaultControllerBase : BaseController
{
    protected IActionResult VaultResult<T>(ApplicationResult<T> result) where T : class?
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsSuccess)
            return Result(result);

        var status = result.Errors.Select(e => e.Code.Value).FirstOrDefault() switch
        {
            var c when c == VaultErrorCodes.Forbidden.Value => StatusCodes.Status403Forbidden,
            var c when c == VaultErrorCodes.NotFound.Value => StatusCodes.Status404NotFound,
            var c when c == VaultErrorCodes.Conflict.Value => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };

        var response = new DefaultResponse<object> { TraceId = Activity.Current?.TraceId.ToString() ?? string.Empty };
        response.Errors.AddRange(result.Errors);
        return StatusCode(status, response);
    }

    /// <summary>The signed-in administrator, from the Identity access token.</summary>
    protected VaultActor CurrentUser
    {
        get
        {
            var id = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
            var name = User.FindFirstValue("name") ?? User.FindFirstValue("preferred_username")
                ?? User.FindFirstValue("email") ?? User.Identity?.Name ?? id;
            return new VaultActor(Truncate(id), Truncate(name), VaultActor.User);
        }
    }

    private static string Truncate(string value)
    {
        var clean = new string(value.Where(c => !char.IsControl(c)).ToArray());
        return clean.Length <= 256 ? clean : clean[..256];
    }
}
