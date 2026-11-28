using Andor.Communications.Application;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Application.NotificationTypes;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Foundation.Binder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Communications.Binder.Application;

public static class ApplicationIoc
{
    public static IServiceCollection WithCommunicationApplication(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IAkkaModule, ApplicationAkkaModule>();

        return services.WithNotificationServices(configuration);
    }

    /// <summary>
    /// Notification pipeline without the actor system: request, dispatch, channel senders and
    /// queries. Shared by the API host and the Service Bus function host.
    /// </summary>
    public static IServiceCollection WithNotificationServices(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<NotificationOptions>()
            .Bind(configuration.GetSection(NotificationOptions.SectionName));

        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<INotificationTypeValidator, NotificationTypeValidator>();

        services.TryAddSingleton<IPushProvider, NotConfiguredPushProvider>();
        services.AddScoped<INotificationChannelSender, EmailChannelSender>();
        services.AddScoped<INotificationChannelSender, PushChannelSender>();
        services.AddScoped<INotificationChannelSender, InAppChannelSender>();

        services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
        services.AddScoped<INotificationRequestService, NotificationRequestService>();
        services.AddScoped<INotificationTestSendService, NotificationTestSendService>();
        services.AddScoped<INotificationCommandsService, NotificationCommandsService>();
        services.AddScoped<INotificationQueriesService, NotificationQueriesService>();

        services.AddScoped<INotificationTypeCommandsService, NotificationTypeCommandsService>();
        services.AddScoped<INotificationTypeQueriesService, NotificationTypeQueriesService>();

        services.AddScoped<IRequestCommunicationService, RequestCommunicationService>();

        services.AddScoped<IMessageQueriesService, MessageQueriesService>();

        return services;
    }
}