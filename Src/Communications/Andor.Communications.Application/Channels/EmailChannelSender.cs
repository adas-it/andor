using Andor.Application.Communications.Interfaces;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application.Channels;

/// <summary>Sends to the recipient's inbox through the in-house SMTP gateway.</summary>
public class EmailChannelSender(ISMTP smtp) : INotificationChannelSender
{
    /// <summary>
    /// Reserved domain (RFC 2606) of the e2e test users. It can never receive mail, so it is never sent, which also keeps
    /// SmtpConfig:EmailTest from redirecting every test e-mail to a real inbox.
    /// </summary>
    public const string TestEmailDomain = "@familybudget.test";

    public NotificationChannel Channel => NotificationChannel.Email;

    public async Task<ChannelSendResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.RecipientEmail))
        {
            return ChannelSendResult.Skipped("Recipient has no email address.");
        }

        if (message.RecipientEmail.Trim().EndsWith(TestEmailDomain, StringComparison.OrdinalIgnoreCase))
        {
            return ChannelSendResult.Skipped($"Test address ({TestEmailDomain}); not delivered.");
        }

        await smtp.Handler(message.RecipientEmail, message.Body, message.Subject, cancellationToken);
        return ChannelSendResult.Sent();
    }
}
