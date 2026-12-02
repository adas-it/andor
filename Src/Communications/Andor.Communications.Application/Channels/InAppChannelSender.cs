using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.Messages;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application.Channels;

/// <summary>
/// Makes the notice available inside the application (the bell), stored as a <see cref="Message"/>
/// that the recipient lists through GET /v1/communications/messages.
/// </summary>
public class InAppChannelSender(ICommandsMessageRepository messageRepository) : INotificationChannelSender
{
    public NotificationChannel Channel => NotificationChannel.InApp;

    public async Task<ChannelSendResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        if (message.RecipientId is not { } recipientId)
        {
            return ChannelSendResult.Skipped("In-app delivery requires a registered recipient.");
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
