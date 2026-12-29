using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.Messages;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application.Channels;

/// <summary>
/// Sends to the browsers and phones of the recipient through the configured <see cref="IPushProvider"/>. When none
/// receives it (no device, or push not configured) the notice goes to the in-app inbox instead, unless the
/// notification has an in-app delivery of its own.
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

        if (provider.IsConfigured)
        {
            var content = new PushContent(message.Subject, message.Body, message.Values?.GetValueOrDefault(ChannelMessage.PathKey),
                message.NotificationId.ToString("N"));
            if (await provider.SendAsync(recipientId, content, cancellationToken) > 0)
            {
                return ChannelSendResult.Sent();
            }
        }

        if (message.AlsoInApp)
        {
            return ChannelSendResult.Skipped("The recipient has no device with push turned on.");
        }

        var (result, inbox) = Message.New(recipientId, message.Subject, message.Body, message.TypeKey, message.ValuesJson());
        if (result.IsFailure || inbox is null)
        {
            throw new InvalidOperationException(
                string.Join("; ", result.Errors.Select(e => e.Message)));
        }

        await messageRepository.PersistAsync(inbox, cancellationToken);
        return ChannelSendResult.Sent();
    }
}
