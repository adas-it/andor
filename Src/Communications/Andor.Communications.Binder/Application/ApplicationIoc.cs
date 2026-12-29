using Andor.Communications.Application;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Application.NotificationTypes;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Foundation.Binder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Communications.Binder.Application;

public static class ApplicationIoc
{
    public static IServiceCollection WithCommunicationApplication(this IServiceCollection services)
    {
        services.AddSingleton<IAkkaModule, ApplicationAkkaModule>();

        return services.WithNotificationServices();
    }

    /// <summary>
    /// Notification pipeline without the actor system: requests, commands and queries. Delivery lives in the Function.
    /// </summary>
    private static IServiceCollection WithNotificationServices(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<INotificationTypeValidator, NotificationTypeValidator>();

        services.AddScoped<INotificationRequestService, NotificationRequestService>();
        services.AddScoped<IContactService, ContactService>();
        services.AddScoped<IMarketingPreferenceService, MarketingPreferenceService>();
        services.AddScoped<IPushDeviceService, PushDeviceService>();
        services.AddScoped<INotificationTestSendService, NotificationTestSendService>();
        services.AddScoped<INotificationCommandsService, NotificationCommandsService>();
        services.AddScoped<INotificationQueriesService, NotificationQueriesService>();

        services.AddScoped<INotificationTypeCommandsService, NotificationTypeCommandsService>();
        services.AddScoped<INotificationTypeQueriesService, NotificationTypeQueriesService>();

        services.AddScoped<IMessageQueriesService, MessageQueriesService>();

        return services;
    }
}