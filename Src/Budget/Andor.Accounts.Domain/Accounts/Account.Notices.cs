using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// A notice about something in the account, to Communications' "request-notification" queue (shape of its
/// <c>RequestNotificationInput</c>). <c>UserId</c> is the recipient. Type and templates are seeded by Communications.
/// </summary>
public sealed record AccountNoticeDomainEvent : DomainEvent, IQueueRoutedDomainEvent
{
    public const string Queue = "RequestNotification";
    public const string EditReverted = "movement-edit-reverted";
    public const string MovementsImported = "movements-imported";

    public string QueueName => Queue;

    public required string Type { get; init; }
    public Dictionary<string, string> Values { get; init; } = [];
    public string? IdempotencyKey { get; init; }
    public string Trigger { get; init; } = "accounts.notice";
    public List<string>? Channels { get; init; } = ["in_app"];
}

public partial class Account
{
    private void RaiseNotice(string type, Guid recipient, string idempotencyKey, Dictionary<string, string> values)
    {
        values["<account>"] = Name?.Value ?? string.Empty;
        RaiseDomainEvent(new AccountNoticeDomainEvent
        {
            Id = Id.Value,
            EventName = nameof(AccountNoticeDomainEvent),
            UserId = recipient,
            Type = type,
            IdempotencyKey = idempotencyKey,
            Values = values,
        });
    }
}
