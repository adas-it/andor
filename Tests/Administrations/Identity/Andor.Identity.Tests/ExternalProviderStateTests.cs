using System.Security.Claims;
using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Andor.Identity.RestApi.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Andor.Identity.Tests;

/// <summary>Enabling or disabling an external provider through the administration controller.</summary>
public sealed class ExternalProviderStateTests : IAsyncDisposable
{
    private readonly ServiceProvider services;

    public ExternalProviderStateTests()
    {
        var name = Guid.NewGuid().ToString("N");
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddDataProtection().UseEphemeralDataProtectionProvider();
        collection.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        collection.AddSingleton(TimeProvider.System);
        collection.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(name));
        collection.AddScoped<IIdentityDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        _ = collection.AddAuthentication().AddExternalProviders();
        services = collection.BuildServiceProvider();
    }

    public async ValueTask DisposeAsync() => await services.DisposeAsync();

    private static ExternalProviderInput Provider(string key = "entra")
        => new(key, "Microsoft Entra ID", "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/v2.0", "client-id", "s3cret-value-123", null);

    private ExternalProvidersAdministrationController NewController(IServiceProvider scope)
    {
        var db = scope.GetRequiredService<AppDbContext>();
        var clock = AccountFixture.Clock();
        var accounts = AccountFixture.Service(db, clock);
        var groups = AccountFixture.Groups(db, clock);
        var externalSignIn = new ExternalSignInService(db, clock);
        var controller = new ExternalProvidersAdministrationController(
            accounts,
            groups,
            new ExternalGroupMappingService(new ExternalGroupMappingRepository(db), accounts, groups, externalSignIn),
            externalSignIn,
            scope.GetRequiredService<ExternalProviderStore>(),
            services.GetRequiredService<ExternalProviderRegistry>(),
            new ExternalProviderDiagnostics(Mock.Of<IHttpClientFactory>()),
            AccountFixture.Audit(db, clock));
        _ = ControllerContextFixture.Attach(controller);
        controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
        return controller;
    }

    [Fact]
    public async Task SetState_ForAProviderWithoutAStateRow_CreatesTheStateAndEnablesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scope = services.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<ExternalProviderStore>().CreateAsync(Provider(), cancellationToken);
        created.Succeeded.Should().BeTrue(string.Join(",", created.Errors));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ExternalProviderStates.RemoveRange(db.ExternalProviderStates);
        await db.SaveChangesAsync(cancellationToken);
        var controller = NewController(scope.ServiceProvider);

        var response = await controller.SetState("entra", new ExternalProviderStateRequest(true), cancellationToken);

        response.Should().BeOfType<NoContentResult>();
        var state = await db.ExternalProviderStates.AsNoTracking().SingleAsync(cancellationToken);
        state.Provider.Should().Be("entra");
        state.Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task SetState_ForAnExistingStateRow_UpdatesItWithoutDuplicating()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scope = services.CreateAsyncScope();
        _ = await scope.ServiceProvider.GetRequiredService<ExternalProviderStore>().CreateAsync(Provider(), cancellationToken);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var controller = NewController(scope.ServiceProvider);
        _ = await controller.SetState("entra", new ExternalProviderStateRequest(true), cancellationToken);

        var response = await controller.SetState("entra", new ExternalProviderStateRequest(false), cancellationToken);

        response.Should().BeOfType<NoContentResult>();
        var state = await db.ExternalProviderStates.AsNoTracking().SingleAsync(cancellationToken);
        state.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task SetState_ForAnUnknownProvider_IsNotFound()
    {
        await using var scope = services.CreateAsyncScope();
        var controller = NewController(scope.ServiceProvider);

        var response = await controller.SetState("missing", new ExternalProviderStateRequest(true), TestContext.Current.CancellationToken);

        response.Should().BeAssignableTo<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().ExternalProviderStates.AnyAsync(TestContext.Current.CancellationToken))
            .Should().BeFalse();
    }
}
