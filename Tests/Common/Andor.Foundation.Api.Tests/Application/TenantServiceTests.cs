using Andor.Foundation.Application;
using Microsoft.Extensions.Configuration;

namespace Andor.Foundation.Api.Tests.Application;

public class TenantServiceTests
{
    private static IConfiguration Configuration(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public void GetTenants_ReturnsTheTenantsOfTheConfiguration()
    {
        var service = new TenantService(Configuration(new()
        {
            ["Tenants:0:Name"] = "alpha",
            ["Tenants:0:DatabaseType"] = TenantService.SQLServer,
            ["Tenants:0:ConnectionString"] = "Server=fake;Database=alpha",
            ["Tenants:1:Name"] = "beta",
            ["Tenants:1:DatabaseType"] = "InMemory",
            ["Tenants:1:ConnectionString"] = "",
        }));

        var tenants = service.GetTenants();

        tenants.Should().Equal(
            new Tenant("alpha", "SQLServer", "Server=fake;Database=alpha"),
            new Tenant("beta", "InMemory", ""));
        service.Tenants.Should().BeSameAs(tenants);
    }

    [Fact]
    public void Constructor_WithoutATenantsSection_Throws()
    {
        var act = () => new TenantService(Configuration([]));

        act.Should().Throw<InvalidOperationException>().WithMessage("*Tenants*");
    }
}
