using System.Net;
using System.Text.Json;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Domain.PushDevices;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Infrastructure;

/// <summary>
/// Web Push (RFC 8030) to the browsers and installed web apps a person registered. The content is encrypted for the
/// device, so the push services of Google, Apple, Mozilla and Microsoft cannot read it. A device its push service no
/// longer knows is forgotten.
/// </summary>
public sealed class WebPushProvider(
    PushServiceClient client,
    ICommandsPushDeviceRepository devices,
    IOptions<WebPushOptions> options,
    IOptions<AppLinksOptions> appLinks,
    ILogger<WebPushProvider> logger) : IPushProvider
{
    /// <summary>A phone that is off gets the notice when it comes back within a day; later it would be stale.</summary>
    private const int TimeToLiveSeconds = 24 * 60 * 60;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.PublicKey) && !string.IsNullOrWhiteSpace(options.Value.PrivateKey);

    public async Task<int> SendAsync(RecipientId recipientId, PushContent content, CancellationToken cancellationToken)
    {
        var registered = await devices.GetByRecipientAsync(recipientId, cancellationToken);
        if (registered.Count == 0)
        {
            return 0;
        }

        using var authentication = new VapidAuthentication(options.Value.PublicKey, options.Value.PrivateKey) { Subject = Subject() };
        var payload = JsonSerializer.Serialize(content, Json);
        var delivered = 0;
        Exception? failure = null;
        foreach (var device in registered)
        {
            try
            {
                await client.RequestPushMessageDeliveryAsync(SubscriptionOf(device), new PushMessage(payload)
                {
                    TimeToLive = TimeToLiveSeconds,
                    Urgency = PushMessageUrgency.High,
                }, authentication, VapidAuthenticationScheme.Vapid, cancellationToken);
                delivered++;
            }
            catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                await devices.RemoveAsync(device, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Push to device {DeviceId} failed.", device.Id.Value);
                failure = ex;
            }
        }

        // With one device reached the notice is not repeated there only because another one failed.
        return delivered == 0 && failure is not null
            ? throw new InvalidOperationException("No device accepted the push.", failure)
            : delivered;
    }

    private string Subject()
        => string.IsNullOrWhiteSpace(options.Value.Subject) ? appLinks.Value.PublicUrl.TrimEnd('/') : options.Value.Subject;

    private static PushSubscription SubscriptionOf(PushDevice device)
    {
        var subscription = new PushSubscription { Endpoint = device.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, device.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, device.Auth);
        return subscription;
    }
}
