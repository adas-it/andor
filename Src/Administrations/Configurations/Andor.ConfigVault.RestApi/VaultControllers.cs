using System.Security.Claims;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.ConfigVault.RestApi;

/// <summary>Service startup: returns the decrypted values assigned to the calling service's token.</summary>
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/vault")]
[Authorize(Policy = VaultPermissions.ReaderPolicy)]
public sealed class VaultController(IVaultBootstrapService bootstrap) : VaultControllerBase
{
    [HttpGet("bootstrap")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<VaultBootstrapResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> BootstrapAsync(CancellationToken cancellationToken)
    {
        var id = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return VaultResult(await bootstrap.BootstrapAsync(VaultCredentialId.Load(id), cancellationToken).ConfigureAwait(false));
    }
}

/// <summary>
/// Administration (portal). Identity access token with scope <c>configvault.admin</c>; each operation also requires its
/// <c>configvault:*</c> permission, granted to administrator groups in <c>ConfigVault:Permissions</c>.
/// </summary>
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/vault/management")]
[Authorize(Policy = VaultPermissions.Read)]
[RequestSizeLimit(131072)]
public sealed class VaultManagementController(IVaultManagementService management) : VaultControllerBase
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<VaultManagementView>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReadAsync(CancellationToken cancellationToken)
        => VaultResult(await management.ReadAsync(cancellationToken).ConfigureAwait(false));

    [HttpPut("secrets/{name}/value")]
    [MapToApiVersion("1.0")]
    [Authorize(Policy = VaultPermissions.RotateSecrets)]
    [ProducesResponseType(typeof(DefaultResponse<VaultManagementView>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetValueAsync([FromRoute] string name, [FromBody] SetVaultSecretValueRequest request,
        CancellationToken cancellationToken)
        => VaultResult(await management.SetValueAsync(name, request, CurrentUser, cancellationToken).ConfigureAwait(false));

    [HttpPut("secrets/{name}/access")]
    [MapToApiVersion("1.0")]
    [Authorize(Policy = VaultPermissions.Manage)]
    [ProducesResponseType(typeof(DefaultResponse<VaultManagementView>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetAccessAsync([FromRoute] string name, [FromBody] SetVaultSecretAccessRequest request,
        CancellationToken cancellationToken)
        => VaultResult(await management.SetAccessAsync(name, request, CurrentUser, cancellationToken).ConfigureAwait(false));

    [HttpPost("services/{service}/tokens")]
    [MapToApiVersion("1.0")]
    [Authorize(Policy = VaultPermissions.Manage)]
    [ProducesResponseType(typeof(DefaultResponse<VaultCredentialIssuedResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> IssueTokenAsync([FromRoute] string service, [FromBody] IssueServiceTokenRequest request,
        CancellationToken cancellationToken)
        => VaultResult(await management.IssueTokenAsync(service, request, CurrentUser, cancellationToken).ConfigureAwait(false));

    [HttpPost("tokens/{id:guid}/revoke")]
    [MapToApiVersion("1.0")]
    [Authorize(Policy = VaultPermissions.RevokeTokens)]
    [ProducesResponseType(typeof(DefaultResponse<VaultManagementView>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevokeTokenAsync([FromRoute] Guid id, CancellationToken cancellationToken)
        => VaultResult(await management.RevokeTokenAsync(id, CurrentUser, cancellationToken).ConfigureAwait(false));
}
