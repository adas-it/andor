using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;
using Andor.Shared.Lookups;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Application.Notifications;

/// <summary>
/// The single entry point for "send this notice to this person": resolves the notification type,
/// enriches the recipient (consent, email, language), picks the channels and stores one
/// <see cref="Notification"/> with a delivery per channel. Delivery then happens through the outbox and
/// the "send-communication" queue, or inline when <see cref="NotificationDispatchMode.InProcess"/>.
/// Requests with an idempotency key that was already accepted return the stored notification.
/// </summary>
public class NotificationRequestService(
    ICommandsNotificationTypeRepository typeRepository,
    ICommandsNotificationRepository notificationRepository,
    ICommandsRecipientRepository recipientRepository,
    INotificationDispatcher dispatcher,
    IOptions<NotificationOptions> options,
    TimeProvider timeProvider) : INotificationRequestService
{
    public Task<ApplicationResult<NotificationAcceptedOutput?>> RequestAsync(
        RequestNotificationInput input, Guid requestedBy, CancellationToken cancellationToken)
        => RequestAsync(input, requestedBy, null, cancellationToken);

    public async Task<ApplicationResult<NotificationAcceptedOutput?>> RequestAsync(
        RequestNotificationInput input, Guid requestedBy, bool? dispatchInline, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationAcceptedOutput?>.Success();
        var inline = dispatchInline ?? options.Value.DispatchMode == NotificationDispatchMode.InProcess;

        var idempotencyKey = string.IsNullOrWhiteSpace(input.IdempotencyKey)
            ? Guid.NewGuid().ToString("N")
            : input.IdempotencyKey.Trim();

        if (idempotencyKey.Length > Notification.IdempotencyKeyMaxLength)
        {
            return response.AddError(NotificationErrors.Validation()
                .ChangeInnerMessage($"IdempotencyKey must have at most {Notification.IdempotencyKeyMaxLength} characters."));
        }

        var existing = await notificationRepository.GetByIdempotencyKeyAsync(idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            if (inline && existing.Deliveries.Any(d => d.NeedsDelivery))
            {
                await DispatchInlineAsync(existing, cancellationToken);
            }

            return response.SetData(existing.ToAcceptedOutput(duplicate: true));
        }

        var type = await ResolveTypeAsync(input, cancellationToken);
        if (type is null)
        {
            return response.AddError(NotificationErrors.TypeNotFound());
        }

        var recipientEmail = input.RecipientEmail;
        var contentLanguage = input.ContentLanguage;
        RecipientId? recipientId = input.RecipientId is { } rawRecipient && rawRecipient != Guid.Empty
            ? RecipientId.Load(rawRecipient)
            : null;
        var values = input.Values is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(input.Values);

        // Guid.Empty counts as "no user": Outbox events carry UserId as a non-nullable Guid.
        if (input.UserId is { } userId && userId != Guid.Empty)
        {
            var recipient = await recipientRepository.GetByIdAsync(RecipientId.Load(userId), cancellationToken);
            if (recipient is null)
            {
                return response.AddError(RequestCommunicationErrors.RecipientNotFound());
            }

            if (!recipient.Active)
            {
                return response.AddError(RequestCommunicationErrors.RecipientInactive());
            }

            if (type.Category == NotificationCategory.Marketing && !recipient.MarketingOptIn)
            {
                return response.AddError(RequestCommunicationErrors.MarketingConsentRequired());
            }

            recipientEmail = recipient.Email;
            contentLanguage ??= Language.GetById(recipient.PreferredLanguageId).ISO;
            recipientId = recipient.Id;
            values.TryAdd("<name>", recipient.Name);
        }
        else if (recipientId is null && !string.IsNullOrWhiteSpace(recipientEmail))
        {
            // Only an address (e.g. an account invite): a registered user with it also gets the In-app/Push notice
            // and their language; anyone else gets the e-mail only, in the caller's language or the default one.
            var recipient = await recipientRepository.GetByEmailAsync(recipientEmail.Trim(), cancellationToken);
            if (recipient is { Active: true })
            {
                recipientId = recipient.Id;
                contentLanguage ??= Language.GetById(recipient.PreferredLanguageId).ISO;
                values.TryAdd("<name>", recipient.Name);
            }

            contentLanguage ??= Language.Portuguese.ISO;
        }

        if ((recipientId is null && string.IsNullOrWhiteSpace(recipientEmail)) || string.IsNullOrWhiteSpace(contentLanguage))
        {
            return response.AddError(RequestCommunicationErrors.MissingRecipient());
        }

        var channels = ResolveChannels(type, input.Channels, response);
        if (channels is null)
        {
            return response;
        }

        // Without a registered recipient In-app/Push can never be delivered; keep the e-mail instead of failing them.
        if (recipientId is null && channels.Contains(NotificationChannel.Email))
        {
            channels.RemoveAll(c => c == NotificationChannel.InApp || c == NotificationChannel.Push);
        }

        var (result, notification) = Notification.New(type, channels, recipientId, recipientEmail, contentLanguage,
            values, input.Variant, idempotencyKey, input.Trigger, timeProvider.GetUtcNow().UtcDateTime);

        if (result.IsFailure || notification is null)
        {
            await HandleNotificationResult.Handle(result, response);
            return response;
        }

        if (!inline)
        {
            notification.RequestDispatch(requestedBy);
        }

        await notificationRepository.PersistAsync(notification, cancellationToken);

        if (inline)
        {
            await DispatchInlineAsync(notification, cancellationToken);
        }

        return response.SetData(notification.ToAcceptedOutput(duplicate: false));
    }

    internal Task DispatchInlineAsync(Notification notification, CancellationToken cancellationToken)
        => dispatcher is NotificationDispatcher concrete
            ? concrete.DispatchAsync(notification, cancellationToken)
            : dispatcher.DispatchAsync(notification.Id.Value, cancellationToken);

    private async Task<NotificationType?> ResolveTypeAsync(RequestNotificationInput input, CancellationToken cancellationToken)
    {
        if (input.TypeId is { } typeId && typeId != Guid.Empty)
        {
            return await typeRepository.GetByIdAsync(NotificationTypeId.Load(typeId), cancellationToken);
        }

        return string.IsNullOrWhiteSpace(input.Type)
            ? null
            : await typeRepository.GetByKeyAsync(NotificationType.NormalizeKey(input.Type), cancellationToken);
    }

    private static List<NotificationChannel>? ResolveChannels(
        NotificationType type,
        IReadOnlyCollection<string>? requested,
        ApplicationResult<NotificationAcceptedOutput?> response)
    {
        var enabled = type.Channels;
        if (requested is null || requested.Count == 0)
        {
            if (enabled.Count == 0)
            {
                response.AddError(NotificationErrors.NoChannel());
                return null;
            }

            return enabled.ToList();
        }

        var channels = new List<NotificationChannel>();
        foreach (var name in requested)
        {
            var channel = NotificationChannel.FromName(name);
            if (channel is null || channel == NotificationChannel.Undefined)
            {
                response.AddError(NotificationErrors.InvalidChannel().ChangeInnerMessage($"Unknown channel '{name}'."));
                return null;
            }

            if (enabled.Contains(channel))
            {
                channels.Add(channel);
            }
        }

        if (channels.Count == 0)
        {
            response.AddError(NotificationErrors.NoChannel());
            return null;
        }

        return channels;
    }
}
