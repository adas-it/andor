namespace Andor.Identity.RestApi.Controllers;

using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

/// <summary>Enables external identity providers and maintains their group mappings. Every change revokes the provider's sessions.</summary>
[ApiController]
[Route("v1/external-providers")]
[Authorize(Policy = AdministrationApi.Policy)]
public sealed class ExternalProvidersAdministrationController(
    IIdentityDbContext db, AccountService accounts, ExternalSignInService externalSignIn, IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DefaultResponse<IReadOnlyList<ExternalProviderResponse>>>> List(CancellationToken cancellationToken)
    {
        var enabled = await externalSignIn.EnabledProvidersAsync(cancellationToken);
        IReadOnlyList<ExternalProviderResponse> providers = ExternalProviders.List(configuration)
            .Select(provider => new ExternalProviderResponse(
                provider.Key, provider.Name, provider.Authority, provider.GroupClaim, enabled.Contains(provider.Key)))
            .ToArray();
        return Ok(AdministrationApi.Envelope(providers));
    }

    [HttpPut("{provider}")]
    public async Task<IActionResult> SetState(
        string provider, [FromBody] ExternalProviderStateRequest request, CancellationToken cancellationToken)
    {
        if (ExternalProviders.Find(configuration, provider) is null)
            return ProviderNotFound();

        var state = await db.ExternalProviderStates.FindAsync([provider], cancellationToken);
        if (state is null)
            db.ExternalProviderStates.Add(state = new ExternalProviderState { Provider = provider });
        state.Enabled = request.Enabled;
        await db.SaveChangesAsync(cancellationToken);
        if (!request.Enabled)
            await externalSignIn.RevokeSessionsAsync(provider, cancellationToken);
        return NoContent();
    }

    [HttpGet("{provider}/mappings")]
    public async Task<IActionResult> Mappings(string provider, CancellationToken cancellationToken)
    {
        if (ExternalProviders.Find(configuration, provider) is null)
            return ProviderNotFound();

        var mappings = await db.ExternalGroupMappings.AsNoTracking()
            .Where(mapping => mapping.Provider == provider)
            .OrderBy(mapping => mapping.Priority).ThenBy(mapping => mapping.ExternalGroup)
            .Select(mapping => new ExternalGroupMappingResponse(mapping.Id, mapping.ExternalGroup, mapping.AndorGroup, mapping.Priority))
            .ToListAsync(cancellationToken);
        var groups = (await accounts.GetGroupsAsync(cancellationToken))
            .Where(group => !accounts.Options.IsAdministratorGroup(group))
            .Select(group => new UsersListGroupResponse(group, group))
            .ToArray();
        return Ok(AdministrationApi.Envelope(new ExternalGroupMappingsResponse(provider, mappings, groups)));
    }

    [HttpPost("{provider}/mappings")]
    public async Task<IActionResult> CreateMapping(
        string provider, [FromBody] ExternalGroupMappingRequest request, CancellationToken cancellationToken)
    {
        if (ExternalProviders.Find(configuration, provider) is null)
            return ProviderNotFound();

        var mapping = new ExternalGroupMapping { Id = Guid.NewGuid(), Provider = provider };
        var result = await SaveMappingAsync(mapping, request, isNew: true, cancellationToken);
        if (!result.Succeeded)
            return AdministrationApi.Failure(this, result);

        return StatusCode(StatusCodes.Status201Created, AdministrationApi.Envelope(
            new ExternalGroupMappingResponse(mapping.Id, mapping.ExternalGroup, mapping.AndorGroup, mapping.Priority)));
    }

    [HttpPut("{provider}/mappings/{id:guid}")]
    public async Task<IActionResult> UpdateMapping(
        string provider, Guid id, [FromBody] ExternalGroupMappingRequest request, CancellationToken cancellationToken)
    {
        var mapping = await db.ExternalGroupMappings.SingleOrDefaultAsync(
            item => item.Id == id && item.Provider == provider, cancellationToken);
        if (mapping is null)
            return MappingNotFound();

        return AdministrationApi.NoContentOrFailure(this, await SaveMappingAsync(mapping, request, isNew: false, cancellationToken));
    }

    [HttpDelete("{provider}/mappings/{id:guid}")]
    public async Task<IActionResult> DeleteMapping(string provider, Guid id, CancellationToken cancellationToken)
    {
        var mapping = await db.ExternalGroupMappings.SingleOrDefaultAsync(
            item => item.Id == id && item.Provider == provider, cancellationToken);
        if (mapping is null)
            return MappingNotFound();

        db.ExternalGroupMappings.Remove(mapping);
        await db.SaveChangesAsync(cancellationToken);
        await externalSignIn.RevokeSessionsAsync(provider, cancellationToken);
        return NoContent();
    }

    private async Task<AccountResult> SaveMappingAsync(
        ExternalGroupMapping mapping, ExternalGroupMappingRequest request, bool isNew, CancellationToken cancellationToken)
    {
        var externalGroup = request.ExternalGroup.Trim();
        var andorGroup = request.AndorGroup.Trim();
        if (externalGroup.Length == 0 || andorGroup.Length == 0 || accounts.Options.IsAdministratorGroup(andorGroup)
            || !(await accounts.GetGroupsAsync(cancellationToken)).Contains(andorGroup, StringComparer.Ordinal))
            return AccountResult.Invalid([AccountErrors.InvalidMappingGroup]);

        if (await db.ExternalGroupMappings.AnyAsync(
                item => item.Provider == mapping.Provider && item.ExternalGroup == externalGroup && item.Id != mapping.Id,
                cancellationToken))
            return AccountResult.Conflict(AccountErrors.DuplicateMapping);

        mapping.ExternalGroup = externalGroup;
        mapping.AndorGroup = andorGroup;
        mapping.Priority = request.Priority;
        if (isNew)
            db.ExternalGroupMappings.Add(mapping);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return AccountResult.Conflict(AccountErrors.DuplicateMapping);
        }

        await externalSignIn.RevokeSessionsAsync(mapping.Provider, cancellationToken);
        return AccountResult.Ok;
    }

    private IActionResult ProviderNotFound()
        => AdministrationApi.Failure(this, new AccountResult(AccountOutcome.NotFound, [AccountErrors.ProviderNotFound]));

    private IActionResult MappingNotFound()
        => AdministrationApi.Failure(this, new AccountResult(AccountOutcome.NotFound, [AccountErrors.MappingNotFound]));
}
