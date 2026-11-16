using System.ComponentModel.DataAnnotations;

namespace Andor.Users.WebApi.Contracts;

public sealed record ExternalProviderResponse(string Key, string Name, string Authority, string GroupClaim, bool Enabled);

public sealed record ExternalProviderStateRequest(bool Enabled);

public sealed record ExternalGroupMappingResponse(Guid Id, string ExternalGroup, string AndorGroup, int Priority);

public sealed record ExternalGroupMappingsResponse(
    string Provider,
    IReadOnlyList<ExternalGroupMappingResponse> Mappings,
    IReadOnlyList<UsersListGroupResponse> Groups);

public sealed class ExternalGroupMappingRequest
{
    [Required, StringLength(256, MinimumLength = 1)]
    public string ExternalGroup { get; init; } = "";

    [Required, StringLength(128, MinimumLength = 1)]
    public string AndorGroup { get; init; } = "";

    [Range(0, 10000)]
    public int Priority { get; init; }
}
