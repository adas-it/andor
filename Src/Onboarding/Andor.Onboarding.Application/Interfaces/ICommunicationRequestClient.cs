using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Onboarding.Application.Interfaces;

/// <summary>
/// Requests a notification by publishing onto Communications' "request-notification" queue. Communications.Service
/// consumes it, enriches from its Recipient projection, gates Marketing sends on consent and hands the delivery to its
/// Azure Function.
/// </summary>
public interface ICommunicationRequestClient
{
    /// <param name="type">Key of the notification type, e.g. "welcome".</param>
    Task<DomainResult> RequestAsync(
        string type,
        Guid? userId,
        string? recipientEmail,
        string? contentLanguage,
        Dictionary<string, string>? values,
        CancellationToken cancellationToken);
}
