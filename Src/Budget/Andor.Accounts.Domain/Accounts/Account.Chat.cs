using Andor.Accounts.Domain.FinancialMovements;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>One changed field of a movement, as the chat shows it ("Alimentação → Lazer").</summary>
public sealed record MovementFieldChange(string Field, string? From, string? To);

/// <summary>
/// Integration event for the Chat module (spec chat-conta §1): a movement was edited, deleted or reverted by someone
/// other than the person who created it. Only the fields the chat talks about (category, subcategory, value, date,
/// payment method, split lines). Broadcast on the Accounts topic.
/// </summary>
public sealed record AccountMovementChangedByOtherDomainEvent : DomainEvent
{
    public Guid MovementId { get; init; }
    public string MovementName { get; init; } = string.Empty;
    public Guid CreatorUserId { get; init; }

    /// <summary>edited | deleted | reverted.</summary>
    public string Action { get; init; } = "edited";

    public List<MovementFieldChange> Changes { get; init; } = [];
}

public partial class Account
{
    /// <summary>Fields the chat mentions; anything else (name, description, status…) does not produce a chat message.</summary>
    public static readonly IReadOnlySet<string> ChatFields =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "category", "subCategory", "value", "date", "paymentMethod", "lines" };

    /// <summary>Raises the chat event when <paramref name="editorUserId"/> is not the creator and something the chat cares about changed.</summary>
    public void RaiseMovementChangedByOther(FinancialMovement movement, string action, IReadOnlyList<MovementDiff> diffs, Guid editorUserId)
    {
        if (movement.CreatedByUserId == editorUserId || movement.CreatedByUserId == Guid.Empty)
        {
            return;
        }

        var changes = diffs.Where(d => ChatFields.Contains(d.Field)).Select(d => new MovementFieldChange(d.Field, d.From, d.To)).ToList();
        if (action != "deleted" && changes.Count == 0)
        {
            return;
        }

        RaiseDomainEvent(new AccountMovementChangedByOtherDomainEvent
        {
            Id = Id.Value,
            UserId = editorUserId,
            EventName = nameof(AccountMovementChangedByOtherDomainEvent),
            MovementId = movement.Id.Value,
            MovementName = movement.Name,
            CreatorUserId = movement.CreatedByUserId,
            Action = action,
            Changes = changes,
        });
    }
}
