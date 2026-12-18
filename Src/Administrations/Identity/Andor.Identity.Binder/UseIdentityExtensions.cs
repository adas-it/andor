using Andor.Authentication.Jwt;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Andor.Identity.Infrastructure.Consumers;
using Andor.Identity.RestApi;
using Andor.Identity.RestApi.Controllers;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;

namespace Andor.Identity.Binder;

/// <summary>Composition root of the Identity module: persistence, OpenIddict, authentication, accounts and the provisioning consumer.</summary>
public static class UseIdentityExtensions
{
    public static WebApplicationBuilder UseIdentity(this WebApplicationBuilder builder)
    {
        builder.Services.AddControllersWithViews().UseApi();
        builder.Services.AddScoped<IIdentityDbContext>(serviceProvider => serviceProvider.GetRequiredService<AppDbContext>());

        // Kestrel sits behind Azure's ingress, which terminates TLS and forwards plain HTTP.
        // Without this, OpenIddict sees every request as HTTP and rejects it (ID2083).
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        builder.Services.AddScoped<IPasswordHasher<ApplicationUser>, PasswordHasher<ApplicationUser>>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddOptions<AccountOptions>().Bind(builder.Configuration.GetSection(AccountOptions.SectionName));
        // Application name kept from the former Andor.Users.WebApi host: changing it would invalidate
        // existing sign-in cookies and the protected MFA secrets.
        builder.Services.AddDataProtection()
            .SetApplicationName("Andor.Users.WebApi")
            .PersistKeysToDbContext<AppDbContext>();
        builder.Services.AddSingleton<TotpMfaService>();
        builder.Services.AddScoped<AccountService>();
        builder.Services.AddSingleton<IPasswordResetSender, PasswordResetSender>();
        builder.Services.AddScoped<UserGroupService>();
        builder.Services.AddScoped<IExternalGroupMappingRepository, ExternalGroupMappingRepository>();
        builder.Services.AddScoped<ExternalGroupMappingService>();
        builder.Services.AddScoped<AuditTrail>();
        builder.Services.AddScoped<UsersQuery>();
        builder.Services.AddScoped<ExternalSignInService>();

        builder.Services.AddDbContext<AppDbContext>(options =>
        {
            var conn = builder.Configuration.GetConnectionString("DefaultConnection");
            _ = options.UseSqlServer(conn);
            _ = options.UseOpenIddict();
        });

        builder.Services.AddOpenIddict()
            .AddCore(opt =>
            {
                _ = opt.UseEntityFrameworkCore()
                    .UseDbContext<AppDbContext>();
            })
            .AddServer(opt =>
            {
                _ = opt.AllowPasswordFlow();
                _ = opt.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
                _ = opt.AllowRefreshTokenFlow();
                _ = opt.AllowClientCredentialsFlow();

                _ = opt.SetAuthorizationEndpointUris("/connect/authorize");
                _ = opt.SetTokenEndpointUris("/connect/token");
                _ = opt.SetEndSessionEndpointUris("/connect/logout");

                _ = opt.RegisterScopes(
                    OpenIddictConstants.Scopes.Email,
                    OpenIddictConstants.Scopes.Profile,
                    OpenIddictConstants.Scopes.Roles,
                    OpenIddictConstants.Scopes.OfflineAccess,
                    "users.write",
                    "communications.write",
                    "communications.admin",
                    "configvault.admin",
                    "subscriptions.admin",
                    "accounts.admin",
                    "subscriptions.read",
                    AdministrationApi.Scope,
                    McpTokens.Scope,
                    McpTokens.WriteScope);

                // The MCP URL people paste in Claude is the resource it asks a token for (RFC 8707): only that one is
                // accepted, by any client (the audience that opens the MCP endpoint is set by the authorization code).
                // (the list itself is added from McpClientOptions when the options are built, see below)
                _ = opt.IgnoreResourcePermissions();

                // MCP clients (Claude) look for the OAuth metadata first and register themselves (RFC 7591).
                _ = opt.SetConfigurationEndpointUris("/.well-known/openid-configuration", "/.well-known/oauth-authorization-server");
                _ = opt.AddEventHandler<OpenIddict.Server.OpenIddictServerEvents.HandleConfigurationRequestContext>(handler =>
                    handler.UseInlineHandler(context =>
                    {
                        context.Metadata["registration_endpoint"] =
                            new Uri(context.BaseUri!, McpClientsController.RegistrationPath).AbsoluteUri;
                        return default;
                    }));

                _ = opt.AddServerCertificates(builder.Configuration);

                _ = opt.DisableAccessTokenEncryption();

                _ = opt.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            })
            .AddValidation(opt =>
            {
                _ = opt.UseLocalServer();
                _ = opt.UseAspNetCore();
                // A token issued to Claude (MCP) is for Accounts' MCP endpoint only, never for these APIs.
                _ = opt.RejectMcpTokensOutsideMcp();
            });

        builder.Services.Configure<McpClientOptions>(
            builder.Configuration.GetSection(McpClientOptions.SectionName));
        builder.Services.AddOptions<OpenIddict.Server.OpenIddictServerOptions>()
            .Configure<Microsoft.Extensions.Options.IOptions<McpClientOptions>>((server, mcp) =>
            {
                foreach (var resource in mcp.Value.Resources)
                {
                    if (Uri.TryCreate(resource.TrimEnd('/'), UriKind.Absolute, out var uri))
                    {
                        server.Resources.Add(uri);
                        server.Resources.Add(new Uri(uri.AbsoluteUri.TrimEnd('/') + "/"));
                    }
                }
            });
        builder.Services.AddMcpRegistrationRateLimits();

        builder.Services.AddAccountAuthentication().AddExternalProviders();

        builder.Services.AddAuthorization(options =>
        {
            // Bearer tokens issued to the administration portal: scope users.admin plus an administrator group
            // (the "groups" claim, or the role claim of tokens issued before groups existed).
            // Bound exactly like the AccountOptions the services use, so both agree on who is an administrator.
            var accountOptions = new AccountOptions();
            builder.Configuration.GetSection(AccountOptions.SectionName).Bind(accountOptions);
            var administratorGroups = accountOptions.AdministratorGroups;
            options.AddPolicy(AdministrationApi.Policy, policy => policy
                .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.HasScope(AdministrationApi.Scope))
                .RequireAssertion(context => GroupClaims.IsInAnyGroup(context.User, administratorGroups)));
        });

        // Anonymous first-password endpoint used by the Kenobi signup (origins come from Cors:AllowedOrigins below).
        builder.Services.AddInitialPasswordRateLimits();
        builder.Services.AddSignInRateLimits();

        builder.Services.AddCors(options =>
        {
            var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
            options.AddPolicy("AllowSwaggerOrigins", policy =>
                policy.WithOrigins(allowedOrigins)
                      .AllowAnyHeader()
                      .AllowAnyMethod());
        });

        builder.Services.AddOptions<IdentityProvisioningQueueOptions>()
            .Bind(builder.Configuration.GetSection(IdentityProvisioningQueueOptions.SectionName));

        builder.Services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<IdentityProvisioningQueueOptions>>().Value;

            var clientOptions = new ServiceBusClientOptions
            {
                TransportType = ServiceBusTransportType.AmqpWebSockets,
            };

            // An explicit connection string takes precedence (e.g. local dev via User Secrets). This is a
            // Listen-only SAS scoped to just this one queue — not the app's broader ServiceBus credential.
            if (!string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                return new ServiceBusClient(options.ConnectionString, clientOptions);
            }

            var credentialOptions = new DefaultAzureCredentialOptions();

            // Locally there is no IMDS endpoint, so the ManagedIdentity probe hangs and fails.
            if (builder.Environment.IsDevelopment())
            {
                credentialOptions.ExcludeManagedIdentityCredential = true;
                credentialOptions.ExcludeWorkloadIdentityCredential = true;
            }

            return new ServiceBusClient(
                options.FullyQualifiedNamespace,
                new DefaultAzureCredential(credentialOptions),
                clientOptions);
        });

        // Without real queue settings (fresh local checkout) the consumer would fail at startup; sign-in and
        // administration still work without it.
        var provisioningQueue = builder.Configuration.GetSection(IdentityProvisioningQueueOptions.SectionName);
        if (IsConfigured(provisioningQueue["ConnectionString"]) || IsConfigured(provisioningQueue["FullyQualifiedNamespace"]))
            builder.Services.AddHostedService<IdentityProvisioningConsumer>();

        return builder;
    }

    /// <summary>Applies migrations, seeds the OpenIddict clients and bootstraps the first administrator.</summary>
    public static async Task InitializeIdentityAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.Database.MigrateAsync();

        if (!app.Environment.IsDevelopment() && !ServerCertificates.AreConfigured(app.Configuration))
            app.Logger.LogWarning("Tokens are signed with development certificates: every new container signs everybody out. "
                + "Restart Identity after ConfigVault has its certificates.");

        // Providers created in the portal are stored in the database; their sign-in schemes are added here.
        await app.Services.GetRequiredService<ExternalProviderRegistry>().RefreshAsync();

        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        // Local tooling only: its secret is public (this repository is public), so outside Development the client
        // is not created and one seeded by an earlier version is removed.
        var consoleClient = await manager.FindByClientIdAsync(ConsoleClientId);
        if (app.Environment.IsDevelopment())
        {
            if (consoleClient is null)
            {
                _ = await manager.CreateAsync(new OpenIddictApplicationDescriptor
                {
                    ClientId = ConsoleClientId,
                    ClientSecret = "secret",
                    DisplayName = "Console Client",
                    Permissions =
                    {
                        OpenIddictConstants.Permissions.Endpoints.Token,
                        OpenIddictConstants.Permissions.GrantTypes.Password
                    }
                });
            }
        }
        else if (consoleClient is not null)
        {
            await manager.DeleteAsync(consoleClient);
            app.Logger.LogWarning("Removed the development-only OpenIddict client '{ClientId}'.", ConsoleClientId);
        }

        // Service-to-service client: lets Onboarding call Users.Service's POST /users and
        // Communications.Service's POST /communications/requests with a client-credentials token
        // instead of those endpoints trusting Service Bus alone. Outside Development the secret must
        // come from ConfigVault: the fallback is public, so startup fails without it. Upserted (not just
        // created-once) so adding a new scope here actually reaches an already-seeded client on
        // redeploy, the same way EnsureSpaClientAsync does for the SPA clients below.
        var onboardingServiceConfig = app.Configuration.GetSection("OpenIddictClients:OnboardingService");
        var onboardingServiceSecret = ClientSecretOrDevelopmentFallback(
            app, "OpenIddictClients:OnboardingService:ClientSecret", "dev-only-onboarding-service-secret");
        var onboardingServiceClientId = onboardingServiceConfig["ClientId"] ?? "onboarding-service";

        var existingOnboardingServiceClient = await manager.FindByClientIdAsync(onboardingServiceClientId);

        var onboardingServiceDescriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = onboardingServiceClientId,
            ClientSecret = onboardingServiceSecret,
            ClientType = OpenIddictConstants.ClientTypes.Confidential,
            DisplayName = "Onboarding Service",
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.ClientCredentials,
                OpenIddictConstants.Permissions.Prefixes.Scope + "users.write",
                OpenIddictConstants.Permissions.Prefixes.Scope + "communications.write"
            }
        };

        if (existingOnboardingServiceClient is null)
        {
            _ = await manager.CreateAsync(onboardingServiceDescriptor);
        }
        else
        {
            await manager.UpdateAsync(existingOnboardingServiceClient, onboardingServiceDescriptor);
        }

        var webAppConfig = app.Configuration.GetSection("OpenIddictClients:WebApp");
        await EnsureSpaClientAsync(
            manager,
            clientId: webAppConfig["ClientId"] ?? "web-app",
            displayName: webAppConfig["DisplayName"] ?? "Web Application",
            redirectUris: webAppConfig.GetSection("RedirectUris").Get<string[]>() ?? [],
            permissions:
            [
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Prefixes.Scope + "users.write",
                OpenIddictConstants.Permissions.Scopes.Profile
            ]);

        var adminWebConfig = app.Configuration.GetSection("OpenIddictClients:AdminWeb");
        await EnsureAdminWebClientAsync(
            manager,
            clientId: adminWebConfig["ClientId"] ?? "andor-admin-web",
            clientSecret: ClientSecretOrDevelopmentFallback(
                app, "OpenIddictClients:AdminWeb:ClientSecret", "dev-only-andor-admin-web-secret"),
            redirectUris: adminWebConfig.GetSection("RedirectUris").Get<string[]>() ?? ["https://localhost:7158/signin-oidc"],
            postLogoutRedirectUris: adminWebConfig.GetSection("PostLogoutRedirectUris").Get<string[]>()
                ?? ["https://localhost:7158/signout-callback-oidc"]);

        var thrawnConfig = app.Configuration.GetSection("OpenIddictClients:Thrawn");
        await EnsureThrawnClientAsync(
            manager,
            clientId: thrawnConfig["ClientId"] ?? "thrawn",
            redirectUris: thrawnConfig.GetSection("RedirectUris").Get<string[]>() ?? ["http://localhost:3002/auth/callback"],
            postLogoutRedirectUris: thrawnConfig.GetSection("PostLogoutRedirectUris").Get<string[]>()
                ?? ["http://localhost:3002/auth/logout-callback"]);

        // Groups first: the bootstrap administrator joins the Admin group created here.
        await scope.ServiceProvider.GetRequiredService<UserGroupService>().SeedAsync(CancellationToken.None);
        await BootstrapAdministratorAsync(scope.ServiceProvider, app.Configuration);

        var kenobiConfig = app.Configuration.GetSection("OpenIddictClients:Kenobi");
        await EnsureSpaClientAsync(
            manager,
            clientId: kenobiConfig["ClientId"] ?? "kenobi",
            displayName: kenobiConfig["DisplayName"] ?? "Kenobi SPA",
            redirectUris: kenobiConfig.GetSection("RedirectUris").Get<string[]>() ?? [],
            permissions:
            [
                OpenIddictConstants.Permissions.GrantTypes.Password,
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Prefixes.Scope + OpenIddictConstants.Scopes.OfflineAccess
            ]);
    }

    private static async Task EnsureSpaClientAsync(
        IOpenIddictApplicationManager manager,
        string clientId,
        string displayName,
        IReadOnlyCollection<string> redirectUris,
        IReadOnlyCollection<string> permissions)
    {
        var existingClient = await manager.FindByClientIdAsync(clientId);

        var descriptor = new OpenIddictApplicationDescriptor();
        if (existingClient is not null)
            await manager.PopulateAsync(descriptor, existingClient);

        descriptor.ClientId = clientId;
        descriptor.DisplayName = displayName;

        descriptor.Permissions.Clear();
        foreach (var permission in permissions)
            _ = descriptor.Permissions.Add(permission);

        descriptor.RedirectUris.Clear();
        foreach (var uri in redirectUris)
            _ = descriptor.RedirectUris.Add(new Uri(uri));

        if (existingClient is null)
            _ = await manager.CreateAsync(descriptor);
        else
            await manager.UpdateAsync(existingClient, descriptor);
    }

    // Confidential client of the administration portal (Andor.Admin.Web): authorization code + PKCE, users.admin.
    private static async Task EnsureAdminWebClientAsync(
        IOpenIddictApplicationManager manager,
        string clientId,
        string clientSecret,
        IReadOnlyCollection<string> redirectUris,
        IReadOnlyCollection<string> postLogoutRedirectUris)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientSecret = clientSecret,
            ClientType = OpenIddictConstants.ClientTypes.Confidential,
            ConsentType = OpenIddictConstants.ConsentTypes.Implicit,
            DisplayName = "Andor Administration",
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + AdministrationApi.Scope,
                OpenIddictConstants.Permissions.Prefixes.Scope + "communications.admin",
                OpenIddictConstants.Permissions.Prefixes.Scope + "configvault.admin",
                OpenIddictConstants.Permissions.Prefixes.Scope + "subscriptions.admin",
                OpenIddictConstants.Permissions.Prefixes.Scope + "accounts.admin",
            },
            Requirements = { OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var uri in redirectUris)
            _ = descriptor.RedirectUris.Add(new Uri(uri));
        foreach (var uri in postLogoutRedirectUris)
            _ = descriptor.PostLogoutRedirectUris.Add(new Uri(uri));

        var existingClient = await manager.FindByClientIdAsync(clientId);
        if (existingClient is null)
            _ = await manager.CreateAsync(descriptor);
        else
            await manager.UpdateAsync(existingClient, descriptor);
    }

    // Public SPA client of the Thrawn administration portal: authorization code + PKCE + refresh token, admin scopes.
    private static async Task EnsureThrawnClientAsync(
        IOpenIddictApplicationManager manager,
        string clientId,
        IReadOnlyCollection<string> redirectUris,
        IReadOnlyCollection<string> postLogoutRedirectUris)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ConsentType = OpenIddictConstants.ConsentTypes.Implicit,
            DisplayName = "Thrawn Admin SPA",
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + OpenIddictConstants.Scopes.OfflineAccess,
                OpenIddictConstants.Permissions.Prefixes.Scope + AdministrationApi.Scope,
                OpenIddictConstants.Permissions.Prefixes.Scope + "communications.admin",
                OpenIddictConstants.Permissions.Prefixes.Scope + "configvault.admin",
                OpenIddictConstants.Permissions.Prefixes.Scope + "subscriptions.admin",
                OpenIddictConstants.Permissions.Prefixes.Scope + "accounts.admin",
            },
            Requirements = { OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var uri in redirectUris)
            _ = descriptor.RedirectUris.Add(new Uri(uri));
        foreach (var uri in postLogoutRedirectUris)
            _ = descriptor.PostLogoutRedirectUris.Add(new Uri(uri));

        var existingClient = await manager.FindByClientIdAsync(clientId);
        if (existingClient is null)
            _ = await manager.CreateAsync(descriptor);
        else
            await manager.UpdateAsync(existingClient, descriptor);
    }

    // Creates the first administrator ("Admin" / "changeme" unless Identity:BootstrapAdministrator overrides it) when
    // none exists. The account must change its password (and enroll MFA) at the first sign-in.
    private static async Task BootstrapAdministratorAsync(IServiceProvider services, IConfiguration configuration)
    {
        var accounts = services.GetRequiredService<AccountService>();
        var settings = configuration.GetSection(BootstrapAdministrator.SectionName).Get<BootstrapAdministrator>();
        var (result, user) = await accounts.EnsureBootstrapAdministratorAsync(settings, CancellationToken.None);

        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Andor.Identity.BootstrapAdministrator");
        if (!result.Succeeded)
            logger.LogError("Bootstrap administrator could not be created: {Errors}", string.Join(", ", result.Errors));
        else if (user is not null)
            logger.LogWarning(
                "Created bootstrap administrator '{UserName}'; change its password and enroll MFA at first sign-in.",
                user.UserName);
    }

    private static bool IsConfigured(string? value)
        => !string.IsNullOrWhiteSpace(value) && !value.Contains("REPLACE_WITH", StringComparison.Ordinal);

    private const string ConsoleClientId = "console";

    /// <summary>
    /// The configured client secret; in Development only, the given fallback when none is set. The fallbacks are in a
    /// public repository, so any other environment refuses to start rather than seed a client anyone could use.
    /// </summary>
    internal static string ClientSecretOrDevelopmentFallback(WebApplication app, string key, string developmentFallback)
    {
        var configured = app.Configuration[key];
        if (IsConfigured(configured))
            return configured!;

        if (app.Environment.IsDevelopment())
            return developmentFallback;

        throw new InvalidOperationException(
            $"'{key}' is not configured. Outside Development it must come from ConfigVault; the development fallback is public.");
    }
}
