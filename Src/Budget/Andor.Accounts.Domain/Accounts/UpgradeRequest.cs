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
/// Pure domain event published to the Accounts topic when a member asks the billing owner for a plan upgrade.
/// A dedicated notification consumer translates this event into Communications' <c>RequestNotification</c> queue.
/// </summary>
public sealed record AccountUpgradeRequestedDomainEvent : DomainEvent
{
    public const string Queue = "RequestNotification";
    public const string NotificationType = "account.upgrade_requested";

    public Guid RequestId { get; init; }
    public Guid RequestedBy { get; init; }
    public string RequesterName { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string PlanCode { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
}

public partial class Account
{
    /// <summary>The member asks the billing owner for a plan; the domain event goes through the Outbox with this save.</summary>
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
            RequestId = request.Id,
            RequestedBy = request.RequestedBy,
            RequesterName = requesterName,
            Reason = reason,
            PlanCode = request.PlanCode ?? string.Empty,
            AccountName = Name?.Value ?? string.Empty,
        });
        return result;
    }
}
