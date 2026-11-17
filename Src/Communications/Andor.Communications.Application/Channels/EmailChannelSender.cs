using Andor.Application.Communications.Interfaces;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application.Channels;

/// <summary>Sends to the recipient's inbox through the in-house SMTP gateway.</summary>
public class EmailChannelSender(ISMTP smtp) : INotificationChannelSender
{
    public NotificationChannel Channel => NotificationChannel.Email;

    public async Task<ChannelSendResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.RecipientEmail))
        {
            return ChannelSendResult.Skipped("Recipient has no email address.");
        }

        await smtp.Handler(message.RecipientEmail, message.Body, message.Subject, cancellationToken);
        return ChannelSendResult.Sent();
    }
}
