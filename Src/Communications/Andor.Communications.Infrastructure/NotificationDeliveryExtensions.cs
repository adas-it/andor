using Andor.Application.Communications.Interfaces;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Infrastructure.Communication.Gateway;
using Lib.Net.Http.WebPush;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Communications.Infrastructure;

public static class NotificationDeliveryExtensions
{
    /// <summary>
    /// The delivery side of the notification pipeline: dispatcher, channel senders and gateways. Only the host that
    /// consumes "send-communication" (the Function) registers it; the API only stores and publishes. The host binds
    /// <c>ApplicationSettings</c> (SMTP) and registers the repositories. Push stays off until <c>WebPush</c> has its keys.
    /// </summary>
    public static IServiceCollection AddNotificationDelivery(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<WebPushOptions>().BindConfiguration(WebPushOptions.Section);
        services.AddHttpClient<PushServiceClient>();
        services.AddScoped<IPushProvider, WebPushProvider>();
        services.AddScoped<ISMTP, Smtp>();
        services.AddScoped<INotificationChannelSender, EmailChannelSender>();
        services.AddScoped<INotificationChannelSender, PushChannelSender>();
        services.AddScoped<INotificationChannelSender, InAppChannelSender>();
        services.AddOptions<AppLinksOptions>().BindConfiguration(AppLinksOptions.Section);
        services.AddScoped<INotificationDispatcher, NotificationDispatcher>();

        return services;
    }
}
