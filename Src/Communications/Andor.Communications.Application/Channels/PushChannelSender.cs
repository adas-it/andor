using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application.Channels;

/// <summary>Sends to the recipient's browser or device through the configured <see cref="IPushProvider"/>.</summary>
public class PushChannelSender(IPushProvider provider) : INotificationChannelSender
{
    public NotificationChannel Channel => NotificationChannel.Push;

    public async Task<ChannelSendResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        if (!provider.IsConfigured)
        {
            return ChannelSendResult.Skipped("No push provider is configured.");
        }

        if (message.RecipientId is not { } recipientId)
        {
            return ChannelSendResult.Skipped("Push delivery requires a registered recipient.");
        }

        await provider.SendAsync(recipientId, message.Subject, message.Body, cancellationToken);
        return ChannelSendResult.Sent();
    }
}

public sealed class NotConfiguredPushProvider : IPushProvider
{
    public bool IsConfigured => false;

    public Task SendAsync(RecipientId recipientId, string title, string body, CancellationToken cancellationToken)
        => throw new InvalidOperationException("No push provider is configured.");
}
