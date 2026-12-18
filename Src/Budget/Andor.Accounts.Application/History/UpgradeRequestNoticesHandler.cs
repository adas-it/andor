using System.Text.Json;
using Andor.Accounts.Domain.Accounts;
using Andor.Foundation.Application;

namespace Andor.Accounts.Application.History;

/// <summary>
/// One job: translates <see cref="AccountUpgradeRequestedDomainEvent"/> from the Accounts topic into a
/// Communications <c>RequestNotification</c> queue message for the billing owner.
/// </summary>
public sealed class UpgradeRequestNoticesHandler(IMessageSenderInterface sender) : IAccountEventHandler
{
    private sealed record UpgradeRequestedMessage(
        Guid Id,
        Guid UserId,
        Guid RequestId,
        string RequesterName,
        string Reason,
        string PlanCode,
        string AccountName);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (subject != nameof(AccountUpgradeRequestedDomainEvent))
        {
            return;
        }

        var message = JsonSerializer.Deserialize<UpgradeRequestedMessage>(body);
        if (message is null || message.UserId == Guid.Empty || message.RequestId == Guid.Empty)
        {
            return;
        }

        var key = $"upgrade-request:{message.RequestId:N}";
        var notice = new AccountNoticeDomainEvent
        {
            Id = message.Id,
            EventName = nameof(AccountNoticeDomainEvent),
            UserId = message.UserId,
            Type = AccountUpgradeRequestedDomainEvent.NotificationType,
            IdempotencyKey = key,
            Trigger = "accounts.upgrade-request",
            Channels = ["in_app", "email"],
            Values = new Dictionary<string, string>
            {
                ["<requester>"] = message.RequesterName,
                ["<reason>"] = message.Reason,
                ["<plan>"] = message.PlanCode,
                ["<account>"] = message.AccountName,
                ["<link>"] = "/configuracoes/plano",
            },
        };

        await sender.RoutedQueueSendAsync(AccountUpgradeRequestedDomainEvent.Queue, notice, key, cancellationToken);
    }
}
