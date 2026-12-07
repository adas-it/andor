using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Foundation.Domain.Events;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// "Pedir para {responsável}" (spec avisos-limite §2): a member who does not pay asks the billing owner for a plan.
/// One per member and reason every 7 days (the service answers <c>alreadyRequested</c> inside that window).
/// </summary>
public class UpgradeRequest
{
    public static readonly TimeSpan Antiflood = TimeSpan.FromDays(7);

    public static readonly IReadOnlySet<string> Reasons = new HashSet<string> { "ai_limit", "storage_limit", "history_limit", "other" };

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public Guid BillingOwnerId { get; private set; }
    public string Reason { get; private set; } = "other";
    public string? PlanCode { get; private set; }
    public DateTime CreatedAt { get; private set; }

    protected UpgradeRequest()
    {
    }

    public static UpgradeRequest New(Guid accountId, Guid requestedBy, Guid billingOwnerId, string reason, string? planCode, DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            RequestedBy = requestedBy,
            BillingOwnerId = billingOwnerId,
            Reason = reason,
            PlanCode = planCode is { Length: > 40 } ? planCode[..40] : planCode,
            CreatedAt = utcNow,
        };
}

/// <summary>
/// Goes to Communications' "request-notification" queue (shape of its <c>RequestNotificationInput</c>): an app notice and
/// an e-mail to the billing owner ("{requester} pediu para assinar o {plano}"). <c>UserId</c> is the recipient.
/// </summary>
public sealed record AccountUpgradeRequestedDomainEvent : DomainEvent, IQueueRoutedDomainEvent
{
    public const string Queue = "RequestNotification";
    public const string NotificationType = "account.upgrade_requested";

    public string QueueName => Queue;

    public string Type { get; init; } = NotificationType;
    public Dictionary<string, string> Values { get; init; } = [];
    public string? IdempotencyKey { get; init; }
    public string Trigger { get; init; } = "accounts.upgrade-request";
    public List<string>? Channels { get; init; } = ["in_app", "email"];
}

public partial class Account
{
    /// <summary>The member asks the billing owner for a plan; the notice goes through the Outbox with this save.</summary>
    public DomainResult RequestUpgrade(UpgradeRequest request, string requesterName, string reason)
    {
        ValidateMember(request.RequestedBy);
        if (request.RequestedBy == BillingOwnerUserId)
        {
            AddNotification(nameof(UpgradeRequest), AccountErrorMessages.UserNotMember, AccountErrorCode.UserNotMember);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        RaiseDomainEvent(new AccountUpgradeRequestedDomainEvent
        {
            Id = Id.Value,
            UserId = BillingOwnerUserId,
            EventName = nameof(AccountUpgradeRequestedDomainEvent),
            IdempotencyKey = $"upgrade-request:{request.Id:N}",
            Values = new Dictionary<string, string>
            {
                ["<requester>"] = requesterName,
                ["<reason>"] = reason,
                ["<plan>"] = request.PlanCode ?? string.Empty,
                ["<account>"] = Name?.Value ?? string.Empty,
                ["<link>"] = "/configuracoes/plano",
            },
        });
        return result;
    }
}
