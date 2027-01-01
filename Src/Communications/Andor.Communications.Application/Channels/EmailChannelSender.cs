using Andor.Application.Communications.Interfaces;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.ValueObjects;
using Andor.Application.Common;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Application.Channels;

/// <summary>Sends to the recipient's inbox through the in-house SMTP gateway.</summary>
public class EmailChannelSender(ISMTP smtp, IOptions<ApplicationSettings> settings) : INotificationChannelSender
{
    /// <summary>
    /// Reserved domain (RFC 2606) of the e2e test users. It can never receive mail, so it is never sent, which also keeps
    /// SmtpConfig:EmailTest from redirecting every test e-mail to a real inbox.
    /// </summary>
    public const string TestEmailDomain = "@familybudget.test";

    /// <summary>
    /// Stands for the team's inbox. Whoever requests a notification does not know the SMTP settings; they are resolved
    /// here, where the e-mail is sent. ".invalid" is reserved (RFC 2606) and can never be a real recipient.
    /// </summary>
    public const string TeamAddress = "team@lemven.invalid";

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

        var recipient = message.RecipientEmail;
        if (string.Equals(recipient, TeamAddress, StringComparison.OrdinalIgnoreCase))
        {
            var configured = settings.Value.ContactEmail;
            recipient = string.IsNullOrWhiteSpace(configured) ? settings.Value.SmtpConfig?.Username : configured;
            if (string.IsNullOrWhiteSpace(recipient))
            {
                return ChannelSendResult.Skipped("No contact inbox is configured.");
            }
        }

        await smtp.Handler(recipient, message.Body, message.Subject, cancellationToken);
        return ChannelSendResult.Sent();
    }
}
