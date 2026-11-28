using Andor.Foundation.Domain.Events;

namespace Andor.ConfigVault.Domain.Events;

/// <summary>
/// Audit record of a vault operation. Raised as a domain event so <c>PrincipalContext</c> writes it to the
/// module's Outbox in the same transaction as the change, and the <c>OutboxDispatcher</c> publishes it to the
/// Azure Service Bus audit topic. Never carries secret values, ciphertext or tokens.
/// </summary>
public sealed record VaultAuditEvent : DomainEvent
{
    public const string ModuleName = "ConfigVault";

    public string Module { get; init; } = ModuleName;

    public string ActorId { get; init; } = "";

    public string ActorName { get; init; } = "";

    /// <summary><c>user</c>, <c>service</c> or <c>installer</c>.</summary>
    public string ActorType { get; init; } = "";

    /// <summary>For example <c>secret.value.set</c>, <c>secret.access.set</c>, <c>token.issue</c>.</summary>
    public string Action { get; init; } = "";

    /// <summary>Secret name, service id or credential id the action applies to.</summary>
    public string Resource { get; init; } = "";

    /// <summary><c>success</c> or <c>denied</c>.</summary>
    public string Outcome { get; init; } = Success;

    public const string Success = "success";
    public const string Denied = "denied";

    public static VaultAuditEvent Create(VaultActor actor, string action, string resource, Guid aggregateId,
        DateTime occurredAt, string outcome = Success)
    {
        ArgumentNullException.ThrowIfNull(actor);

        return new VaultAuditEvent
        {
            Id = aggregateId,
            EventName = action,
            EventDate = occurredAt,
            UserId = actor.UserId,
            ActorId = actor.Id,
            ActorName = actor.Name,
            ActorType = actor.Type,
            Action = action,
            Resource = resource,
            Outcome = outcome,
        };
    }
}
