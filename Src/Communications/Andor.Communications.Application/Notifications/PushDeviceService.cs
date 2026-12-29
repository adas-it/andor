using Andor.Communications.Application.Channels;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.PushDevices;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Application.Notifications;

/// <summary>The devices where a person receives push notices.</summary>
public interface IPushDeviceService
{
    /// <summary>What the web app needs to subscribe; a null key means that push is not available.</summary>
    PushSettingsOutput Settings();

    Task<ApplicationResult<object>> RegisterAsync(Guid userId, PushDeviceInput input, CancellationToken cancellationToken);

    /// <summary>Stops the notices on a device of the person. Safe to repeat.</summary>
    Task RemoveAsync(Guid userId, string? endpoint, CancellationToken cancellationToken);
}

public sealed class PushDeviceService(
    ICommandsPushDeviceRepository devices,
    IOptions<WebPushOptions> options,
    TimeProvider timeProvider) : IPushDeviceService
{
    public const int MaxDevices = 20;

    public PushSettingsOutput Settings()
        => new(string.IsNullOrWhiteSpace(options.Value.PublicKey) ? null : options.Value.PublicKey);

    public async Task<ApplicationResult<object>> RegisterAsync(Guid userId, PushDeviceInput input, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<object>.Success();
        var recipientId = RecipientId.Load(userId);
        var device = await devices.GetByEndpointAsync(input.Endpoint?.Trim() ?? string.Empty, cancellationToken);
        if (device is not null)
        {
            var reassigned = device.Reassign(recipientId, input.P256dh, input.Auth);
            if (reassigned.IsFailure)
            {
                await HandleNotificationResult.Handle(reassigned, response);
                return response;
            }
        }
        else
        {
            var (result, created) = PushDevice.New(recipientId, input.Endpoint, input.P256dh, input.Auth, timeProvider.GetUtcNow().UtcDateTime);
            if (result.IsFailure || created is null)
            {
                await HandleNotificationResult.Handle(result, response);
                return response;
            }

            device = created;
            foreach (var oldest in (await devices.GetByRecipientAsync(recipientId, cancellationToken)).Skip(MaxDevices - 1))
            {
                await devices.RemoveAsync(oldest, cancellationToken);
            }
        }

        await devices.PersistAsync(device, cancellationToken);
        return response;
    }

    public async Task RemoveAsync(Guid userId, string? endpoint, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return;
        }

        var device = await devices.GetByEndpointAsync(endpoint.Trim(), cancellationToken);
        if (device is not null && device.RecipientId == RecipientId.Load(userId))
        {
            await devices.RemoveAsync(device, cancellationToken);
        }
    }
}
