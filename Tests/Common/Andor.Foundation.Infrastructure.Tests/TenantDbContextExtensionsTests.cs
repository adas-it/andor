using Andor.Authorizations.Domain;
using Andor.Foundation.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Andor.Foundation.Infrastructure.Tests;

public class TenantDbContextExtensionsTests
{
    private const string FakeConnection = "Server=tenant-db.invalid;Database=fake;User Id=fake;Password=fake;";

    private sealed class TenantContext(DbContextOptions<TenantContext> options) : PrincipalContext(options)
    {
        protected override string OutboxSchema => "Test";
    }

    private static ServiceProvider Provider(string? userTenant, IReadOnlyList<Tenant>? tenants,
        Action<IServiceProvider, DbContextOptionsBuilder>? configure = null)
    {
        var services = new ServiceCollection();
        if (userTenant is not null)
        {
            var currentUser = new Mock<ICurrentUserService>();
            currentUser.Setup(c => c.GetCurrentUser()).Returns(new ApplicationUser(Guid.NewGuid(), "group", true, userTenant));
            services.AddSingleton(currentUser.Object);
        }

        if (tenants is not null)
        {
            var tenantService = new Mock<ITenantService>();
            tenantService.Setup(t => t.GetTenants()).Returns(tenants.ToList());
            services.AddSingleton(tenantService.Object);
        }

        services.WithTenantDbContext<TenantContext>(configure);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void WithTenantDbContext_ForASqlServerTenant_UsesItsConnectionString()
    {
        using var provider = Provider("acme", [new Tenant("acme", TenantService.SQLServer, FakeConnection)]);
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();

        context.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.SqlServer");
        context.Database.GetConnectionString().Should().Contain("tenant-db.invalid");
    }

    [Fact]
    public void WithTenantDbContext_ForATenantThatIsNotSqlServer_LeavesTheProviderToTheCaller()
    {
        using var provider = Provider("acme", [new Tenant("acme", "InMemory", "ignored")],
            (_, builder) => builder.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();

        context.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.InMemory");
    }

    [Theory]
    [InlineData("other")]
    [InlineData("acm")]
    [InlineData("acme-eu")]
    [InlineData("")]
    [InlineData("  ")]
    public void WithTenantDbContext_ForATenantThatIsNotConfigured_RefusesToOpenAnyDatabase(string userTenant)
    {
        // only the exact name counts: a part of it, or none, must never reach another tenant's database
        using var provider = Provider(userTenant, [new Tenant("acme", TenantService.SQLServer, FakeConnection)],
            (_, builder) => builder.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        using var scope = provider.CreateScope();

        var open = () => scope.ServiceProvider.GetRequiredService<TenantContext>();

        open.Should().Throw<InvalidOperationException>().WithMessage("*tenant*");
    }

    [Fact]
    public void WithTenantDbContext_WithoutTenantServices_OnlyRunsTheCallersConfiguration()
    {
        var calls = 0;
        using var provider = Provider(null, null, (_, builder) =>
        {
            calls++;
            builder.UseInMemoryDatabase(Guid.NewGuid().ToString());
        });
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();

        calls.Should().Be(1);
        context.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.InMemory");
    }

    [Fact]
    public async Task ApplyTenantMigrationsAsync_SkipsTenantsThatAreNotSqlServer()
    {
        var tenantService = new Mock<ITenantService>();
        tenantService.Setup(t => t.GetTenants()).Returns([new Tenant("local", "InMemory", "ignored")]);
        await using var provider = new ServiceCollection().AddSingleton(tenantService.Object).BuildServiceProvider();
        var built = 0;

        await provider.ApplyTenantMigrationsAsync<TenantContext>(options =>
        {
            built++;
            return new TenantContext(options);
        });

        built.Should().Be(0);
    }

    [Fact]
    public async Task ApplyTenantMigrationsAsync_BuildsAContextForEachSqlServerTenantFromItsConnectionString()
    {
        var tenantService = new Mock<ITenantService>();
        tenantService.Setup(t => t.GetTenants()).Returns(
        [
            new Tenant("skipped", "InMemory", "ignored"),
            new Tenant("acme", TenantService.SQLServer, FakeConnection),
        ]);
        await using var provider = new ServiceCollection().AddSingleton(tenantService.Object).BuildServiceProvider();
        var connections = new List<string?>();

        // The factory hands back an in-memory context, so no database is touched: migrating it is refused
        // because the provider is not relational, after the SQL Server tenant's options were built.
        var act = () => provider.ApplyTenantMigrationsAsync<TenantContext>(options =>
        {
            using (var probe = new TenantContext(options))
            {
                connections.Add(probe.Database.GetConnectionString());
            }

            return new TenantContext(new DbContextOptionsBuilder<TenantContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        });

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*relational*");
        connections.Should().ContainSingle().Which.Should().Contain("tenant-db.invalid");
    }
}
