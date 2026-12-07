using Andor.Application.Communications.Interfaces;
using Andor.Communications.Infrastructure;
using Andor.Communications.RestApi;
using Andor.ComponentTests.Common;
using Andor.Communications.Infrastructure.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Communications.ComponentTests;

public sealed class CommunicationsApiFactory : ComponentTestWebApplicationFactory<Program, CommunicationContext>
{
    public const string ContactInbox = "team-inbox@example.com";

    public FakeSmtp Smtp { get; } = new();

    protected override string? ConnectionStringName => "Communication";

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        // Tests play the Function's part: they run the dispatcher on what the API stored and published.
        services.AddNotificationDelivery();
        services.RemoveAll(typeof(ISMTP));
        services.AddSingleton<ISMTP>(Smtp);
        services.Configure<Andor.Application.Common.ApplicationSettings>(settings => settings.ContactEmail = ContactInbox);

        // The test identity carries no OpenIddict scopes; authenticated test users may send and administer.
        services.PostConfigure<AuthorizationOptions>(options =>
        {
            var authenticated = new AuthorizationPolicyBuilder(TestAuthHandler.SchemeName)
                .RequireAuthenticatedUser()
                .Build();
            options.AddPolicy(CommunicationPolicies.Send, authenticated);
            options.AddPolicy(CommunicationPolicies.Admin, authenticated);
        });
    }
}
