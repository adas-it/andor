using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Application.Notifications;

/// <summary>
/// Delivers a stored notification channel by channel. Only deliveries that are Pending or Failed are
/// attempted and the notification is saved after each one, so re-running the dispatch (queue redelivery,
/// Function retry or an admin retry) never repeats a channel that was already delivered.
/// <para>
/// Templates are rendered with the notification's values plus <c>&lt;app_url&gt;</c> (the web app address, see
/// <see cref="AppLinksOptions"/>); a value the notification carries with the same key wins.
/// </para>
/// </summary>
public class NotificationDispatcher(
    ICommandsNotificationRepository notificationRepository,
    ICommandsNotificationTypeRepository typeRepository,
    IEnumerable<INotificationChannelSender> senders,
    TimeProvider timeProvider,
    IOptions<AppLinksOptions> appLinks,
    ILogger<NotificationDispatcher> logger) : INotificationDispatcher
{
    private readonly Dictionary<NotificationChannel, INotificationChannelSender> _senders =
        senders.GroupBy(s => s.Channel).ToDictionary(g => g.Key, g => g.Last());

    public async Task<ApplicationResult<NotificationOutput?>> DispatchAsync(Guid notificationId,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationOutput?>.Success();
        var notification = await notificationRepository.GetByIdAsync(NotificationId.Load(notificationId), cancellationToken);
        if (notification is null)
        {
            return response.AddError(NotificationErrors.NotificationNotFound());
        }

        await DispatchAsync(notification, cancellationToken);

        response.SetData(notification.ToOutput());
        if (notification.Deliveries.Any(d => d.Status == DeliveryStatus.Failed))
        {
            response.AddError(NotificationErrors.DeliveryFailed());
        }

        return response;
    }

    private async Task DispatchAsync(Notification notification, CancellationToken cancellationToken)
    {
        var type = await typeRepository.GetByIdAsync(notification.NotificationTypeId, cancellationToken);

        foreach (var delivery in notification.Deliveries.Where(d => d.NeedsDelivery).ToList())
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;

            if (type is null && !notification.IsTest)
            {
                notification.MarkDeliverySkipped(delivery, $"Notification type '{notification.TypeKey}' no longer exists.", now);
                await notificationRepository.PersistAsync(notification, cancellationToken);
                continue;
            }

            if (notification.IsTest)
            {
                await SendTestAsync(notification, delivery, cancellationToken);
                await notificationRepository.PersistAsync(notification, cancellationToken);
                continue;
            }

            var resolution = type!.ResolveTemplate(delivery.Channel, notification.ContentLanguage,
                notification.RequestedVariant, now);

            if (resolution is null)
            {
                notification.MarkDeliverySkipped(delivery,
                    $"No {delivery.Channel.Name} template for language '{notification.ContentLanguage}'.", now);
                await notificationRepository.PersistAsync(notification, cancellationToken);
                continue;
            }

            if (!_senders.TryGetValue(delivery.Channel, out var sender))
            {
                notification.MarkDeliverySkipped(delivery, $"Channel {delivery.Channel.Name} has no sender.", now);
                await notificationRepository.PersistAsync(notification, cancellationToken);
                continue;
            }

            await SendAsync(notification, delivery, resolution.Template, sender, cancellationToken);
            await notificationRepository.PersistAsync(notification, cancellationToken);
        }
    }

    private async Task SendTestAsync(Notification notification, NotificationDelivery delivery,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var content = notification.TestContentFor(delivery.Channel);
        if (content is null || !_senders.TryGetValue(delivery.Channel, out var sender))
        {
            notification.MarkDeliverySkipped(delivery, $"No test content or sender for {delivery.Channel.Name}.", now);
            return;
        }

        var values = RenderValues(notification.Values);
        var message = new ChannelMessage(
            notification.Id.Value,
            notification.TypeKey,
            notification.RecipientId,
            notification.RecipientEmail,
            TemplateRendering.Render(content.Subject, values),
            TemplateRendering.Render(content.Body, values, delivery.Channel == NotificationChannel.Email));

        try
        {
            var result = await sender.SendAsync(message, cancellationToken);
            now = timeProvider.GetUtcNow().UtcDateTime;
            if (result.Outcome == ChannelSendOutcome.Sent)
            {
                notification.MarkTestDeliverySent(delivery, now);
            }
            else
            {
                notification.MarkDeliverySkipped(delivery, result.Reason ?? "Skipped by channel.", now);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Test delivery {NotificationId} on {Channel} failed.", notification.Id.Value,
                delivery.Channel.Name);
            notification.MarkDeliveryFailed(delivery, ex.Message, null, timeProvider.GetUtcNow().UtcDateTime);
        }
    }

    private async Task SendAsync(
        Notification notification,
        NotificationDelivery delivery,
        NotificationTemplate template,
        INotificationChannelSender sender,
        CancellationToken cancellationToken)
    {
        var values = notification.Values;
        var renderValues = RenderValues(values);
        var message = new ChannelMessage(
            notification.Id.Value,
            notification.TypeKey,
            notification.RecipientId,
            notification.RecipientEmail,
            TemplateRendering.Render(template.Subject, renderValues),
            TemplateRendering.Render(template.Body, renderValues, delivery.Channel == NotificationChannel.Email),
            values,
            AlsoInApp: notification.Deliveries.Any(d => d.Channel == NotificationChannel.InApp));

        try
        {
            var result = await sender.SendAsync(message, cancellationToken);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (result.Outcome == ChannelSendOutcome.Sent)
            {
                notification.MarkDeliverySent(delivery, template, now);
            }
            else
            {
                notification.MarkDeliverySkipped(delivery, result.Reason ?? "Skipped by channel.", now);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Delivery of notification {NotificationId} on {Channel} failed.",
                notification.Id.Value, delivery.Channel.Name);
            notification.MarkDeliveryFailed(delivery, ex.Message, template, timeProvider.GetUtcNow().UtcDateTime);
        }
    }

    /// <summary>The notification's values plus <c>&lt;app_url&gt;</c>, unless the notification sets it.</summary>
    private Dictionary<string, string> RenderValues(IReadOnlyDictionary<string, string> values)
    {
        var all = new Dictionary<string, string>(values);
        all.TryAdd(AppLinksOptions.AppUrlKey, appLinks.Value.PublicUrl.TrimEnd('/'));
        all.TryAdd(AppLinksOptions.UnsubscribeTokenKey, string.Empty);
        return all;
    }
}
