using System.ComponentModel.DataAnnotations;

namespace Andor.Identity.Contracts;

public sealed record AuditEntryResponse(
    Guid Id,
    DateTime OccurredAt,
    string Category,
    string Action,
    string Outcome,
    Guid? ActorId,
    string? ActorName,
    string? TargetType,
    string? TargetId,
    string? TargetName,
    string? Details);

public sealed record AuditListResponse(
    IReadOnlyList<AuditEntryResponse> Items,
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Outcomes);

/// <summary>Query string of <c>GET v1/audit</c>; every filter is optional.</summary>
public sealed class AuditListRequest
{
    [StringLength(64)]
    public string? Category { get; init; }

    [StringLength(16)]
    public string? Outcome { get; init; }

    [StringLength(128)]
    public string? Search { get; init; }

    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    [Range(1, 100000)]
    public int Page { get; init; } = 1;

    [Range(1, 200)]
    public int PageSize { get; init; } = 25;
}
