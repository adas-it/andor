using Andor.Communications.Binder.Outbox;
using Andor.Communications.Application.Channels;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Infrastructure;
using Andor.Foundation.Infrastructure.Messaging;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.Binder.Infrastructure;

internal static class InfrastructureIoc
{
    internal static IServiceCollection WithCommunicationInfrastructure(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.WithCommunicationDbContext(configuration);

        services.WithAzureServiceBusMessaging(configuration);

        services.AddMemoryCache();

        services.AddScoped<ICommandsNotificationTypeRepository, CommandsNotificationTypeRepository>();

        services.AddScoped<ICommandsNotificationRepository, CommandsNotificationRepository>();

        services.AddScoped<ICommandsRecipientRepository, CommandsRecipientRepository>();

        services.AddScoped<ICommandsPushDeviceRepository, CommandsPushDeviceRepository>();

        services.AddOptions<WebPushOptions>().Bind(configuration.GetSection(WebPushOptions.Section));

        services.AddScoped<ICommandsMessageRepository, CommandsMessageRepository>();

        services.AddScoped<IOutboxContextProvider, CommunicationOutboxContextProvider>();

        services.AddOutboxDispatcher();

        return services;
    }
}
