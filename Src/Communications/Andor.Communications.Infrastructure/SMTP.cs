using System.Net.Mail;
using Andor.Application.Common;
using Andor.Application.Communications.Interfaces;
using Microsoft.Extensions.Options;

namespace Andor.Infrastructure.Communication.Gateway;

public class Smtp(IOptions<ApplicationSettings> configuration) : ISMTP
{
    public async Task Handler(string recipientMail,
        string body,
        string Subject,
        CancellationToken cancellationToken)
    {
        var smtp = RequireConfig();

        using SmtpClient client = new(smtp.Smtp!, smtp.Port!.Value);

        MailAddress from = new(smtp.Username!, smtp.DisplayName, System.Text.Encoding.UTF8);

        if (!string.IsNullOrEmpty(smtp.EmailTest))
        {
            recipientMail = smtp.EmailTest;
        }

        MailAddress to = new(recipientMail);
        using MailMessage message = new(from, to);

        message.Body = body;
        message.BodyEncoding = System.Text.Encoding.UTF8;
        message.IsBodyHtml = true;
        message.Subject = Subject;
        message.SubjectEncoding = System.Text.Encoding.UTF8;

        client.EnableSsl = true;
        client.Credentials = new System.Net.NetworkCredential(smtp.Username,
            smtp.Password);

        await client.SendMailAsync(message, cancellationToken);
    }

    /// <summary>
    /// The SMTP settings live under <c>ApplicationSettings:SmtpConfig</c> (secrets come from ConfigVault).
    /// A missing section is a configuration problem, so it is reported by name instead of as a NullReferenceException.
    /// </summary>
    private SmtpConfig RequireConfig()
    {
        var smtp = configuration.Value.SmtpConfig;
        var missing = new List<string>();
        if (smtp is null)
        {
            missing.Add("ApplicationSettings:SmtpConfig");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(smtp.Smtp)) missing.Add("Smtp");
            if (smtp.Port is null) missing.Add("Port");
            if (string.IsNullOrWhiteSpace(smtp.Username)) missing.Add("Username");
            if (string.IsNullOrWhiteSpace(smtp.Password)) missing.Add("Password");
        }

        return missing.Count == 0
            ? smtp!
            : throw new InvalidOperationException(
                $"SMTP is not configured. Set ApplicationSettings:SmtpConfig (missing: {string.Join(", ", missing)}).");
    }
}
