using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;

namespace Andor.Communications.Application.Notifications;

/// <summary>
/// "Send a test" from the admin editor. It goes through the same dispatcher and channel senders as a
/// real notification (so SMTP/push problems show up), but the content is the editor's working copy and
/// the subject is prefixed with <see cref="SubjectPrefix"/>. Test notifications are always dispatched
/// inline so the editor gets the result immediately.
/// </summary>
public class NotificationTestSendService(
    ICommandsNotificationTypeRepository typeRepository,
    ICommandsNotificationRepository notificationRepository,
    ICommandsRecipientRepository recipientRepository,
    INotificationDispatcher dispatcher,
    TimeProvider timeProvider) : INotificationTestSendService
{
    public const string SubjectPrefix = "[TEST] ";
    public const string TestTrigger = "admin_test_send";

    public async Task<ApplicationResult<TestSendOutput?>> SendAsync(
        Guid typeId, TestSendInput input, string? changedBy, Guid requestedBy, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<TestSendOutput?>.Success();

        var type = await typeRepository.GetByIdAsync(NotificationTypeId.Load(typeId), cancellationToken);
        if (type is null)
        {
            return response.AddError(NotificationErrors.TypeNotFound());
        }

        var email = (input.RecipientEmail ?? string.Empty).Trim();
        if (email.Length == 0 || email.Length > Notification.EmailMaxLength || !email.Contains('@'))
        {
            return response.AddError(NotificationErrors.Validation().ChangeInnerMessage("A valid recipient email is required."));
        }

        var copy = type.WorkingCopy();
        var enabled = copy.Entries.Where(e => e.Enabled).ToList();

        var language = string.IsNullOrWhiteSpace(input.Language)
            ? enabled.Select(e => e.Language).FirstOrDefault() ?? string.Empty
            : input.Language.Trim();

        var content = new Dictionary<string, TestChannelContent>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in enabled.Where(e => string.Equals(e.Language, language, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(e => e.Variant == NotificationTemplate.DefaultVariant ? 0 : 1))
        {
            content.TryAdd(entry.Channel, new TestChannelContent(SubjectPrefix + entry.Subject, entry.Body));
        }

        var channels = new List<NotificationChannel>();
        if (input.Channels is { Count: > 0 })
        {
            foreach (var name in input.Channels)
            {
                var channel = NotificationChannel.FromName(name);
                if (channel is null || channel == NotificationChannel.Undefined)
                {
                    return response.AddError(NotificationErrors.InvalidChannel().ChangeInnerMessage($"Unknown channel '{name}'."));
                }

                channels.Add(channel);
            }
        }
        else
        {
            channels.AddRange(content.Keys.Select(NotificationChannel.FromName).Where(c => c is not null).Select(c => c!));
        }

        channels = channels.Where(c => content.ContainsKey(c.Name)).Distinct().ToList();
        if (channels.Count == 0)
        {
            return response.AddError(NotificationErrors.NoChannel()
                .ChangeInnerMessage($"There is no content to test in '{language}'."));
        }

        // A registered recipient is what lets the In-app/Push channels land in the inbox (the bell).
        var recipient = await recipientRepository.GetByEmailAsync(email, cancellationToken);

        var (result, notification) = Notification.New(type, channels, recipient?.Id, email, language,
            input.Values ?? new Dictionary<string, string>(), null, $"test-{Guid.NewGuid():N}", TestTrigger,
            timeProvider.GetUtcNow().UtcDateTime);

        if (result.IsFailure || notification is null)
        {
            await HandleNotificationResult.Handle(result, response);
            return response;
        }

        notification.MarkAsTest(content);
        await notificationRepository.PersistAsync(notification, cancellationToken);

        if (dispatcher is NotificationDispatcher concrete)
        {
            await concrete.DispatchAsync(notification, cancellationToken);
        }
        else
        {
            await dispatcher.DispatchAsync(notification.Id.Value, cancellationToken);
        }

        var output = notification.ToAcceptedOutput(false);
        return response.SetData(new TestSendOutput(notification.Id.Value, output.Status, output.Deliveries));
    }
}
