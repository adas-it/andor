using Andor.ComponentTests.Common;
using Andor.Identity.Application;
using Andor.Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Core;
using OpenIddict.EntityFrameworkCore.Models;

namespace Andor.Identity.Tests;

/// <summary>
/// Boots the real Identity service (controllers, OpenIddict, cookie schemes, startup seeding) on an in-memory database.
/// The administration policy keeps its scope and group rules but reads the impersonated test identity instead of a bearer token.
/// </summary>
public sealed class IdentityApiFactory : ComponentTestWebApplicationFactory<Program, AppDbContext>
{
    public static readonly TestUser Administrator = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), "Admin");

    /// <summary>Two factories given the same name see the same data, like two starts of one deployment.</summary>
    public string DatabaseName { get; init; } = $"identity-tests-{Guid.NewGuid():N}";

    /// <summary>The hosting environment, when a test needs one other than the component tests' Development.</summary>
    public string? EnvironmentName { get; init; }

    /// <summary>Far in the future so a lockout it sets is still in force for the cookie checks that read the real clock.</summary>
    public ManualTimeProvider Clock { get; } = new(new DateTimeOffset(2099, 1, 15, 12, 0, 0, TimeSpan.Zero));

    /// <summary>Extra configuration for one test class; applied on top of the defaults.</summary>
    /// <remarks>Test support is on (like a local run) so the per-IP limit of the first-password endpoint does not depend on how many tests ran before.</remarks>
    public Dictionary<string, string?> Settings { get; } = new()
    {
        ["TestSupport:Enabled"] = "true",
        ["OpenIddictClients:Kenobi:RedirectUris:0"] = KenobiRedirectUri,
        ["Mcp:Resources:0"] = "https://gateway.example.test/accounts/mcp",
        ["OpenIddictClients:AdminWeb:RedirectUris:0"] = AdminRedirectUri,
    };

    public const string KenobiRedirectUri = "https://kenobi.example.test/callback";

    /// <summary>Set here so a developer's appsettings.Development.json does not change what the tests expect.</summary>
    public const string AdminRedirectUri = "https://admin.example.test/signin-oidc";

    /// <summary>Stands in for every external identity provider: the connection test and the OpenID Connect back channel go through it.</summary>
    public FakeIdentityProvider Idp { get; } = new();

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.AddHttpClient(ExternalProviderDiagnostics.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Idp);
        services.ConfigureAll<OpenIdConnectOptions>(options => options.BackchannelHttpHandler = Idp);

        services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.RemoveAll<DbContextOptions>();
        services.AddDbContext<AppDbContext>(options => options
            .UseInMemoryDatabase(DatabaseName)
            .UseOpenIddict()
            .AddNoMigrator()
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
        services.RemoveAll<IAuditEventPublisher>();
        services.AddScoped<IAuditEventPublisher>(sp => sp.GetRequiredService<AuditTrail>());
        services.Replace(ServiceDescriptor.Scoped<IOpenIddictApplicationManager, InMemoryApplicationManager>());

        // The shared test authentication makes every request an authenticated one; the browser flows need the real session cookie instead.
        services.PostConfigure<AuthenticationOptions>(options =>
        {
            options.DefaultScheme = AccountAuthentication.SessionScheme;
            options.DefaultAuthenticateScheme = AccountAuthentication.SessionScheme;
            options.DefaultChallengeScheme = AccountAuthentication.SessionScheme;
            options.DefaultForbidScheme = AccountAuthentication.SessionScheme;
        });

        services.PostConfigure<AuthorizationOptions>(options =>
        {
            options.FallbackPolicy = null;
            options.DefaultPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            var real = options.GetPolicy(Andor.Identity.RestApi.Controllers.AdministrationApi.Policy)!;
            options.AddPolicy(Andor.Identity.RestApi.Controllers.AdministrationApi.Policy, policy =>
            {
                policy.AddAuthenticationSchemes(TestAuthHandler.SchemeName).RequireAuthenticatedUser();
                foreach (var requirement in real.Requirements.OfType<Microsoft.AspNetCore.Authorization.Infrastructure.AssertionRequirement>())
                    policy.AddRequirements(requirement);
            });
        });
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        if (EnvironmentName is not null)
            builder.UseEnvironment(EnvironmentName);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));
    }

    /// <summary>A browser-like client: HTTPS (the session cookies are Secure), cookies kept, redirects not followed.</summary>
    public HttpClient CreateBrowser()
        => CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    /// <summary>An administration-portal client carrying the admin scope; <paramref name="caller"/> defaults to an Admin-group token that has no account row.</summary>
    public HttpClient CreateAdminClient(TestUser? caller = null)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        client.SetTestUser(caller ?? Administrator);
        client.SetTestScopes(Andor.Identity.RestApi.Controllers.AdministrationApi.Scope);
        return client;
    }

    /// <summary>The in-memory provider has no migrator; startup calls MigrateAsync, so give the context one that does nothing.</summary>
    public sealed class NoMigrator : IMigrator
    {
        public void Migrate(string? targetMigration = null)
        {
        }

        public Task MigrateAsync(string? targetMigration = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public string GenerateScript(string? fromMigration = null, string? toMigration = null, MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default)
            => string.Empty;

        public bool HasPendingModelChanges() => false;
    }
}

internal static class NoMigratorExtensions
{
    public static DbContextOptionsBuilder AddNoMigrator(this DbContextOptionsBuilder builder)
    {
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new NoMigratorOptionsExtension());
        return builder;
    }
}

internal sealed class NoMigratorOptionsExtension : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services) => services.AddSingleton<IMigrator, IdentityApiFactory.NoMigrator>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => string.Empty;

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
        {
        }
    }
}

/// <summary>OpenIddict deletes with ExecuteDelete, which the in-memory provider does not have.</summary>
public sealed class InMemoryApplicationManager(
    IOpenIddictApplicationCache<OpenIddictEntityFrameworkCoreApplication> cache,
    ILogger<OpenIddictApplicationManager<OpenIddictEntityFrameworkCoreApplication>> logger,
    IOptionsMonitor<OpenIddictCoreOptions> options,
    IOpenIddictApplicationStore<OpenIddictEntityFrameworkCoreApplication> store,
    AppDbContext context)
    : OpenIddictApplicationManager<OpenIddictEntityFrameworkCoreApplication>(cache, logger, options, store)
{
    public override async ValueTask DeleteAsync(OpenIddictEntityFrameworkCoreApplication application, CancellationToken cancellationToken = default)
    {
        context.Remove(application);
        await context.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>An HTTP handler that answers from a delegate; any request nobody expected fails the test instead of reaching the network.</summary>
public sealed class FakeIdentityProvider : HttpMessageHandler
{
    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = request
        => throw new InvalidOperationException($"Unexpected request to {request.RequestUri}.");

    public List<Uri> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        return Task.FromResult(Respond(request));
    }
}
