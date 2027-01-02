using Andor.ComponentTests.Common;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Andor.Subscriptions.Infrastructure.Context;
using Andor.Subscriptions.RestApi;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>Boots the real Subscriptions service (policies included) on an in-memory database seeded with the plans.</summary>
public sealed class SubscriptionsApiFactory : ComponentTestWebApplicationFactory<Program, SubscriptionsContext>
{
    public static readonly TestUser Administrator = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), "Admin");
    public static readonly TestUser EndUser = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"), "Users");

    protected override string? ConnectionStringName => "Subscriptions";

    /// <summary>Stripe stand-in shared by every request of this factory.</summary>
    public FakePaymentProvider Payments { get; } = new();

    public FakeAppStore Apple { get; } = new(BillingProvider.Apple);

    public FakeAppStore Google { get; } = new(BillingProvider.Google);

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IPaymentProvider>(Payments));
        services.RemoveAll<IAppStore>();
        services.AddSingleton<IAppStore>(Apple);
        services.AddSingleton<IAppStore>(Google);
    }

    /// <summary>An Admin Portal client: administrator group and the admin scope.</summary>
    public HttpClient CreateAdminClient()
    {
        var client = CreateAuthenticatedClient(Administrator);
        client.SetTestScopes(SubscriptionPolicies.AdminScope);
        return client;
    }
}
