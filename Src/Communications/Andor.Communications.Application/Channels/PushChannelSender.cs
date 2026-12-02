using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.Messages;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application.Channels;

/// <summary>
/// Sends to the recipient's browser or device through the configured <see cref="IPushProvider"/>.
/// While no provider is configured, the push is recorded in the recipient's in-app inbox instead (the
/// bell lists it through GET /v1/communications/messages), as the former Push partner did.
/// </summary>
public class PushChannelSender(IPushProvider provider, ICommandsMessageRepository messageRepository)
    : INotificationChannelSender
{
    public NotificationChannel Channel => NotificationChannel.Push;

    public async Task<ChannelSendResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        if (message.RecipientId is not { } recipientId)
        {
            return ChannelSendResult.Skipped("Push delivery requires a registered recipient.");
        }

        if (!provider.IsConfigured)
        {
            var (result, inbox) = Message.New(recipientId, message.Subject, message.Body, message.TypeKey, message.ValuesJson());
            if (result.IsFailure || inbox is null)
            {
                throw new InvalidOperationException(
                    string.Join("; ", result.Errors.Select(e => e.Message)));
            }

            await messageRepository.PersistAsync(inbox, cancellationToken);
            return ChannelSendResult.Sent();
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
