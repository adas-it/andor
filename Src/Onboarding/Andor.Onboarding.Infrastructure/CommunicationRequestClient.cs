using Andor.Communications.Contracts.Requests;
using Andor.Foundation.Application;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Application.Interfaces;
using Andor.Onboarding.Domain.Errors;

namespace Andor.Onboarding.Infrastructure;

public sealed class CommunicationRequestClient(IMessageSenderInterface messageSender)
    : ICommunicationRequestClient
{
    private const string QueueKey = "RequestNotification";

    public async Task<DomainResult> RequestAsync(
        string type,
        Guid? userId,
        string? recipientEmail,
        string? contentLanguage,
        Dictionary<string, string>? values,
        CancellationToken cancellationToken)
    {
        var input = new RequestNotificationInput(Type: type, UserId: userId, RecipientEmail: recipientEmail,
            ContentLanguage: contentLanguage, Values: values, Trigger: "onboarding");

        try
        {
            await messageSender.QueueSendAsync(QueueKey, input, Guid.NewGuid().ToString("N"), cancellationToken);
        }
        catch (Exception ex)
        {
            return DomainResult.Failure(errors: new[]
            {
                new Notification(
                    nameof(ICommunicationRequestClient),
                    $"Failed to publish onto the request-notification queue for type '{type}': {ex.Message}",
                    SignupErrorCodes.CommunicationRequestFailed),
            });
        }

        return DomainResult.Success();
    }
}
