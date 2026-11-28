using System.ComponentModel.DataAnnotations;

namespace Andor.Identity.Contracts;

/// <param name="CallbackUrl">The redirect URI to register with the provider.</param>
public sealed record ExternalProviderResponse(
    string Key,
    string Name,
    string Authority,
    string GroupClaim,
    bool Enabled,
    string? ClientId = null,
    string? CallbackUrl = null);

/// <summary>Creates or changes a provider. On update <c>Key</c> is ignored and a blank <c>ClientSecret</c> keeps the stored secret.</summary>
public sealed class ExternalProviderRequest
{
    [StringLength(64)]
    public string? Key { get; init; }

    [Required, StringLength(128, MinimumLength = 1)]
    public string Name { get; init; } = "";

    [Required, StringLength(512, MinimumLength = 1)]
    public string Authority { get; init; } = "";

    [Required, StringLength(256, MinimumLength = 1)]
    public string ClientId { get; init; } = "";

    [StringLength(1024)]
    public string? ClientSecret { get; init; }

    [StringLength(64)]
    public string? GroupClaim { get; init; }
}

public sealed record ExternalProviderStateRequest(bool Enabled);

/// <summary>Checks the discovery metadata of an authority before it is saved.</summary>
public sealed class ExternalProviderConnectionTestRequest
{
    [Required, StringLength(512, MinimumLength = 1)]
    public string Authority { get; init; } = "";
}

/// <param name="FailureCode">invalid_authority, metadata_unavailable, invalid_metadata or issuer_mismatch; null on success.</param>
public sealed record ExternalProviderConnectionTestResponse(bool Success, string? FailureCode, int? HttpStatusCode, long ElapsedMilliseconds);

/// <summary>Group values a user could carry in the provider's group claim, to simulate the mapping.</summary>
public sealed class ExternalMappingTestRequest
{
    [Required, MaxLength(100)]
    public string[] Groups { get; init; } = [];
}

public sealed record ExternalMappingTraceResponse(string ExternalGroup, string AndorGroup, int Priority, bool Matched);

public sealed record ExternalMappingTestResponse(
    bool Granted,
    string? PrimaryGroup,
    IReadOnlyList<string> Groups,
    IReadOnlyList<ExternalMappingTraceResponse> Trace);

public sealed record ExternalGroupMappingResponse(Guid Id, string ExternalGroup, string AndorGroup, int Priority);

/// <param name="AdministratorGroups">
/// Groups that grant administration (<c>Identity:Accounts:AdministratorGroups</c>). Only an administrator can create,
/// change or delete a mapping to one of them, and the portal warns before saving one.
/// </param>
public sealed record ExternalGroupMappingsResponse(
    string Provider,
    IReadOnlyList<ExternalGroupMappingResponse> Mappings,
    IReadOnlyList<UsersListGroupResponse> Groups,
    IReadOnlyList<string>? AdministratorGroups = null);

public sealed class ExternalGroupMappingRequest
{
    [Required, StringLength(256, MinimumLength = 1)]
    public string ExternalGroup { get; init; } = "";

    [Required, StringLength(128, MinimumLength = 1)]
    public string AndorGroup { get; init; } = "";

    [Range(0, 10000)]
    public int Priority { get; init; }
}
