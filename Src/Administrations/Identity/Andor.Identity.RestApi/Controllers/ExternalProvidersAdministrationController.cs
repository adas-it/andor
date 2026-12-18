namespace Andor.Identity.RestApi.Controllers;

using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Enables external identity providers and maintains their group mappings. Every change revokes the provider's sessions.</summary>
[ApiController]
[Route("v1/external-providers")]
[Authorize(Policy = AdministrationApi.Policy)]
public sealed class ExternalProvidersAdministrationController(
    AccountService accounts,
    UserGroupService groups,
    ExternalGroupMappingService mappingService,
    ExternalSignInService externalSignIn,
    ExternalProviderStore store,
    ExternalProviderRegistry registry,
    ExternalProviderDiagnostics diagnostics,
    IAuditEventPublisher audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DefaultResponse<IReadOnlyList<ExternalProviderResponse>>>> List(CancellationToken cancellationToken)
    {
        IReadOnlyList<ExternalProviderResponse> providers = (await store.ListAsync(cancellationToken)).Select(ToResponse).ToArray();
        return Ok(AdministrationApi.Envelope(providers));
    }

    /// <summary>Creates a provider (disabled until an administrator enables it). The secret is stored protected and never returned.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ExternalProviderRequest request, CancellationToken cancellationToken)
    {
        var result = await store.CreateAsync(ToInput(request, request.Key), cancellationToken);
        await AuditProviderAsync(AuditActions.ProviderCreated, request.Key?.Trim() ?? "", request.Name, result, cancellationToken);
        if (!result.Succeeded)
            return AdministrationApi.Failure(this, result);

        var created = (await store.ListAsync(cancellationToken)).Single(item => item.Key == request.Key!.Trim());
        return StatusCode(StatusCodes.Status201Created, AdministrationApi.Envelope(ToResponse(created)));
    }

    /// <summary>Downloads the discovery metadata of an authority and checks it. Nothing is saved; the test is audited.</summary>
    [HttpPost("test-connection")]
    public async Task<IActionResult> TestConnection(
        [FromBody] ExternalProviderConnectionTestRequest request, CancellationToken cancellationToken)
    {
        var result = await diagnostics.TestConnectionAsync(request.Authority, cancellationToken);
        var outcome = result.Success ? AccountResult.Ok : AccountResult.Invalid([result.FailureCode ?? ExternalProviderDiagnostics.MetadataUnavailable]);
        await audit.PublishResultAsync(
            AuditCategories.ExternalProvider, AuditActions.ProviderTested, outcome, AdministrationApi.ActorId(User),
            AuditTargets.ExternalProvider, "authority", request.Authority.Trim(), cancellationToken: cancellationToken);
        return Ok(AdministrationApi.Envelope(
            new ExternalProviderConnectionTestResponse(result.Success, result.FailureCode, result.HttpStatusCode, result.ElapsedMilliseconds)));
    }

    /// <summary>Changes a portal-created provider. Its sessions are revoked because the identity it trusts may have changed.</summary>
    [HttpPut("{provider}/settings")]
    public async Task<IActionResult> Update(
        string provider, [FromBody] ExternalProviderRequest request, CancellationToken cancellationToken)
    {
        var result = await store.UpdateAsync(provider, ToInput(request, provider), cancellationToken);
        await AuditProviderAsync(AuditActions.ProviderUpdated, provider, request.Name, result, cancellationToken);
        if (result.Succeeded)
            _ = await externalSignIn.RevokeSessionsAsync(provider, cancellationToken);

        return AdministrationApi.NoContentOrFailure(this, result);
    }

    /// <summary>Deletes a portal-created provider with its mappings. Removing an administrator mapping needs a current administrator.</summary>
    [HttpDelete("{provider}")]
    public async Task<IActionResult> Delete(string provider, CancellationToken cancellationToken)
    {
        var result = await mappingService.MapsAdministratorGroupAsync(provider, cancellationToken)
            && !await groups.IsAdministratorAsync(AdministrationApi.ActorId(User), cancellationToken)
                ? new AccountResult(AccountOutcome.Forbidden, [AccountErrors.GroupManagementForbidden])
                : await store.DeleteAsync(provider, cancellationToken);
        await AuditProviderAsync(AuditActions.ProviderDeleted, provider, provider, result, cancellationToken);
        if (result.Succeeded)
            _ = await externalSignIn.RevokeSessionsAsync(provider, cancellationToken);

        return AdministrationApi.NoContentOrFailure(this, result);
    }

    [HttpPut("{provider}")]
    public async Task<IActionResult> SetState(
        string provider, [FromBody] ExternalProviderStateRequest request, CancellationToken cancellationToken)
    {
        if (registry.Find(provider) is null)
            return ProviderNotFound();

        await mappingService.SetEnabledAsync(provider, request.Enabled, cancellationToken);
        await audit.PublishResultAsync(
            AuditCategories.ExternalProvider,
            request.Enabled ? AuditActions.ProviderEnabled : AuditActions.ProviderDisabled,
            AccountResult.Ok, AdministrationApi.ActorId(User), AuditTargets.ExternalProvider, provider, provider,
            cancellationToken: cancellationToken);
        return NoContent();
    }

    [HttpGet("{provider}/mappings")]
    public async Task<IActionResult> Mappings(string provider, CancellationToken cancellationToken)
    {
        if (registry.Find(provider) is null)
            return ProviderNotFound();

        var mappings = await mappingService.ListAsync(provider, cancellationToken);
        var andorGroups = (await accounts.GetGroupsAsync(cancellationToken))
            .Select(group => new UsersListGroupResponse(group, group))
            .ToArray();
        var administratorGroups = andorGroups
            .Where(group => accounts.Options.IsAdministratorGroup(group.Name))
            .Select(group => group.Name)
            .ToArray();
        return Ok(AdministrationApi.Envelope(new ExternalGroupMappingsResponse(provider, mappings, andorGroups, administratorGroups)));
    }

    /// <summary>Simulates the sign-in mapping for the given group values. Read-only.</summary>
    [HttpPost("{provider}/mappings/test")]
    public async Task<IActionResult> TestMapping(
        string provider, [FromBody] ExternalMappingTestRequest request, CancellationToken cancellationToken)
    {
        if (registry.Find(provider) is null)
            return ProviderNotFound();

        var preview = await externalSignIn.PreviewMappingAsync(provider, request.Groups, cancellationToken);
        return Ok(AdministrationApi.Envelope(new ExternalMappingTestResponse(
            preview.Granted,
            preview.PrimaryGroup,
            preview.Groups,
            preview.Trace.Select(step => new ExternalMappingTraceResponse(step.ExternalGroup, step.AndorGroup, step.Priority, step.Matched)).ToArray())));
    }

    [HttpPost("{provider}/mappings")]
    public async Task<IActionResult> CreateMapping(
        string provider, [FromBody] ExternalGroupMappingRequest request, CancellationToken cancellationToken)
    {
        if (registry.Find(provider) is null)
            return ProviderNotFound();

        var mapping = new ExternalGroupMapping { Id = Guid.NewGuid(), Provider = provider };
        var result = await SaveMappingAsync(mapping, request, isNew: true, cancellationToken);
        await AuditMappingAsync(AuditActions.MappingCreated, mapping, result, request, cancellationToken);
        if (!result.Succeeded)
            return AdministrationApi.Failure(this, result);

        return StatusCode(StatusCodes.Status201Created, AdministrationApi.Envelope(
            new ExternalGroupMappingResponse(mapping.Id, mapping.ExternalGroup, mapping.AndorGroup, mapping.Priority)));
    }

    [HttpPut("{provider}/mappings/{id:guid}")]
    public async Task<IActionResult> UpdateMapping(
        string provider, Guid id, [FromBody] ExternalGroupMappingRequest request, CancellationToken cancellationToken)
    {
        var mapping = await mappingService.FindAsync(provider, id, cancellationToken);
        if (mapping is null)
            return MappingNotFound();

        var result = await SaveMappingAsync(mapping, request, isNew: false, cancellationToken);
        await AuditMappingAsync(AuditActions.MappingUpdated, mapping, result, request, cancellationToken);
        return AdministrationApi.NoContentOrFailure(this, result);
    }

    [HttpDelete("{provider}/mappings/{id:guid}")]
    public async Task<IActionResult> DeleteMapping(string provider, Guid id, CancellationToken cancellationToken)
    {
        var mapping = await mappingService.FindAsync(provider, id, cancellationToken);
        if (mapping is null)
            return MappingNotFound();

        var result = await mappingService.DeleteAsync(mapping, AdministrationApi.ActorId(User), cancellationToken);
        await audit.PublishResultAsync(
            AuditCategories.ExternalProvider, AuditActions.MappingDeleted, result, AdministrationApi.ActorId(User),
            AuditTargets.GroupMapping, mapping.Id.ToString("D"), provider,
            $"{mapping.ExternalGroup} -> {mapping.AndorGroup}", cancellationToken);
        return AdministrationApi.NoContentOrFailure(this, result);
    }

    private Task<AccountResult> SaveMappingAsync(
        ExternalGroupMapping mapping, ExternalGroupMappingRequest request, bool isNew, CancellationToken cancellationToken)
        => mappingService.SaveAsync(
            mapping, request.ExternalGroup, request.AndorGroup, request.Priority, isNew, AdministrationApi.ActorId(User), cancellationToken);

    /// <summary>A rejected attempt is audited too: a denied change to an administrator mapping is an attempted elevation.</summary>
    private Task AuditMappingAsync(
        string action, ExternalGroupMapping mapping, AccountResult result, ExternalGroupMappingRequest request, CancellationToken cancellationToken)
        => audit.PublishResultAsync(
            AuditCategories.ExternalProvider, action, result, AdministrationApi.ActorId(User),
            AuditTargets.GroupMapping, mapping.Id.ToString("D"), mapping.Provider,
            $"{request.ExternalGroup?.Trim()} -> {request.AndorGroup?.Trim()}", cancellationToken);

    private ExternalProviderResponse ToResponse(ExternalProviderItem item)
        => new(
            item.Key, item.Name, item.Authority, item.GroupClaim, item.Enabled, item.ClientId,
            $"{Request.Scheme}://{Request.Host}{Request.PathBase}/signin-external/{item.Key}");

    private static ExternalProviderInput ToInput(ExternalProviderRequest request, string? key)
        => new(key, request.Name, request.Authority, request.ClientId, request.ClientSecret, request.GroupClaim);

    private Task AuditProviderAsync(string action, string key, string? name, AccountResult result, CancellationToken cancellationToken)
        => audit.PublishResultAsync(
            AuditCategories.ExternalProvider, action, result, AdministrationApi.ActorId(User),
            AuditTargets.ExternalProvider, key, string.IsNullOrWhiteSpace(name) ? key : name.Trim(),
            cancellationToken: cancellationToken);

    private IActionResult ProviderNotFound()
        => AdministrationApi.Failure(this, new AccountResult(AccountOutcome.NotFound, [AccountErrors.ProviderNotFound]));

    private IActionResult MappingNotFound()
        => AdministrationApi.Failure(this, new AccountResult(AccountOutcome.NotFound, [AccountErrors.MappingNotFound]));
}
