using Andor.Authorizations.Domain;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Foundation.Contracts.Results;

namespace Andor.Communications.Application.Interfaces;

/// <summary>
/// Pre-Notification contracts ("rules", "request-communication" and "send-communication"
/// messages) adapted onto <see cref="INotificationRequestService"/>. A rule id is a notification type id
/// and a template title is a variant hint.
/// </summary>
public interface IRequestCommunicationService
{
    Task<ApplicationResult<object?>> RequestAsync(RequestCommunicationInput input, CancellationToken cancellationToken);

    /// <param name="idempotencyKey">The queue message id, so redelivered messages are not sent twice.</param>
    Task<ApplicationResult<object?>> RequestAsync(RequestCommunicationInput input, string? idempotencyKey,
        CancellationToken cancellationToken);

    /// <summary>Sends a legacy <see cref="SendNotificationInput"/> right away (no queue).</summary>
    Task<ApplicationResult<object?>> SendAsync(SendNotificationInput input, string? idempotencyKey,
        CancellationToken cancellationToken);

    Task<ApplicationResult<RuleOutput?>> CreateRuleAsync(CreateRuleInput input, ApplicationUser user,
        CancellationToken cancellationToken);
}
