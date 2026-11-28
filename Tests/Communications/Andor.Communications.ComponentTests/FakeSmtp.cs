using Andor.Application.Communications.Interfaces;

namespace Andor.Communications.ComponentTests;

/// <summary>
/// Replaces the real SMTP sender: production's <c>Smtp</c> opens a real, blocking
/// <see cref="System.Net.Mail.SmtpClient"/> connection using the credentials checked into
/// appsettings, which component tests must never touch. <see cref="FailFor"/> simulates an
/// SMTP outage for one recipient so retries can be exercised.
/// </summary>
public sealed class FakeSmtp : ISMTP
{
    private readonly object _gate = new();

    public List<(string RecipientEmail, string Body, string Subject)> SentMessages { get; } = [];

    public HashSet<string> FailFor { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<(string RecipientEmail, string Body, string Subject)> SentTo(string recipient)
    {
        lock (_gate)
        {
            return SentMessages.Where(m => m.RecipientEmail == recipient).ToList();
        }
    }

    public Task Handler(string recipientMail, string body, string subject, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (FailFor.Contains(recipientMail))
            {
                throw new InvalidOperationException("SMTP unavailable (simulated).");
            }

            SentMessages.Add((recipientMail, body, subject));
        }

        return Task.CompletedTask;
    }
}
