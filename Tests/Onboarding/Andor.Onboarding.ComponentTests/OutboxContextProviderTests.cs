using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure;
using Andor.Foundation.Infrastructure.Outbox;
using Andor.Onboarding.Infrastructure.Context;
using Moq;

namespace Andor.Onboarding.ComponentTests;

/// <summary>The outbox dispatcher drains one Onboarding context per configured SQL Server tenant.</summary>
public sealed class OutboxContextProviderTests
{
    [Fact]
    public void CreateContexts_ReturnsOneContextPerSqlServerTenantAndSkipsTheOthers()
    {
        var tenants = new Mock<ITenantService>();
        tenants.Setup(t => t.GetTenants()).Returns(
        [
            new Tenant("a", TenantService.SQLServer, "Server=.;Database=a;Trusted_Connection=True;"),
            new Tenant("b", "Sqlite", "Data Source=b.db"),
            new Tenant("c", TenantService.SQLServer, "Server=.;Database=c;Trusted_Connection=True;"),
        ]);
        var type = typeof(Andor.Onboarding.Binder.OnboardingExtensions).Assembly
            .GetType("Andor.Onboarding.Binder.Outbox.OnboardingOutboxContextProvider", throwOnError: true)!;
        var provider = (IOutboxContextProvider)Activator.CreateInstance(type, tenants.Object)!;

        var contexts = provider.CreateContexts();

        try
        {
            contexts.Should().HaveCount(2).And.AllBeOfType<OnboardingContext>();
        }
        finally
        {
            foreach (var context in contexts)
            {
                context.Dispose();
            }
        }
    }
}
