using Andor.Users.Application;
using Andor.Users.Application.Interfaces;
using Andor.Users.Binder.Outbox;
using Andor.Users.Infrastructure;
using Andor.Foundation.Infrastructure.Messaging;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Andor.Users.Domain.Users.Repositories;

namespace Andor.Users.Binder.Infrastructure;

internal static class InfrastructureIoc
{
    internal static IServiceCollection WithUserInfrastructure(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.WithUserDbContext(configuration);

        services.WithAzureServiceBusMessaging(configuration);

        services.AddScoped<IQueriesUserRepository, QueriesUserRepository>();

        services.AddScoped<ICommandsUserRepository, CommandsUserRepository>();

        services.AddScoped<IOutboxContextProvider, UserOutboxContextProvider>();

        services.AddOutboxDispatcher();

        services.WithAvatars(configuration);

        return services;
    }

    /// <summary>From the <c>avatars-blob-connection</c> secret (ConfigVault).</summary>
    private static void WithAvatars(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IAvatarService, AvatarService>();
        services.AddScoped<IThumbSharingStore, ThumbSharingStore>();
        services.AddScoped<IPublicThumbService, PublicThumbService>();
        services.AddSingleton<IAvatarImageProcessor, AvatarImageProcessor>();

        var connectionString = configuration["Avatars:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddSingleton<IAvatarStorage>(new AzureBlobAvatarStorage(connectionString,
                configuration["Avatars:ContainerName"] ?? "avatars"));
        }
        else if (string.Equals(configuration["environment"], "Production", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IAvatarStorage, UnavailableAvatarStorage>();
        }
        else
        {
            services.AddSingleton<IAvatarStorage, InMemoryAvatarStorage>();
        }
    }
}
