using Andor.Application.Communications.Interfaces;
using Andor.Communications.RestApi;
using Andor.ComponentTests.Common;
using Andor.Communications.Infrastructure.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Communications.ComponentTests;

public sealed class CommunicationsApiFactory : ComponentTestWebApplicationFactory<Program, CommunicationContext>
{
    public FakeSmtp Smtp { get; } = new();

    protected override string? ConnectionStringName => "Communication";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        // No Service Bus here: deliver inline so the HTTP response reflects the channel outcome.
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Notifications:DispatchMode"] = "InProcess" }));
    }

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.RemoveAll(typeof(ISMTP));
        services.AddSingleton<ISMTP>(Smtp);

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
