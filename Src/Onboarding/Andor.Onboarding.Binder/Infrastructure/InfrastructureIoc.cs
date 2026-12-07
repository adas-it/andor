using Andor.Foundation.Infrastructure.Messaging;
using Andor.Foundation.Infrastructure.Outbox;
using Andor.Onboarding.Application.Interfaces;
using Andor.Onboarding.Binder.Outbox;
using Andor.Onboarding.Domain.Repositories;
using Andor.Onboarding.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Onboarding.Binder.Infrastructure;

internal static class InfrastructureIoc
{
    internal static IServiceCollection WithOnboardingInfrastructure(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.WithOnboardingDbContext(configuration);

        services.WithAzureServiceBusMessaging(configuration);

        services.AddScoped<ICommandsSignupRequestRepository, CommandsSignupRequestRepository>();

        services.AddScoped<IOutboxContextProvider, OnboardingOutboxContextProvider>();

        services.AddHostedService<OutboxDispatcher>();

        services.AddScoped<ICommunicationRequestClient, CommunicationRequestClient>();

        // Invite link tokens are checked with Accounts (anonymous preview) through service discovery
        // (appsettings Accounts:BaseUrl, the Aspire resource name); no credential is involved.
        services.AddHttpClient<IInviteLinkClient, AccountsInviteLinkClient>(client =>
            client.BaseAddress = new Uri(configuration[AccountsInviteLinkClient.BaseUrlSetting]
                ?? throw new InvalidOperationException($"{AccountsInviteLinkClient.BaseUrlSetting} must be configured.")));

        return services;
    }
}
