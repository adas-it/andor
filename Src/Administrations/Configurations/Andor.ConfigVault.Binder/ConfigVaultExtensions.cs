using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Andor.Authentication.Jwt;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Infrastructure;
using Andor.ConfigVault.RestApi;
using Andor.Foundation.Infrastructure.Messaging;
using Andor.Foundation.Infrastructure.Outbox;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;

namespace Andor.ConfigVault.Binder;

/// <summary>Composition root of the ConfigVault module.</summary>
public static class ConfigVaultExtensions
{
    public const string PermissionsSection = "ConfigVault:Permissions";

    private const string SelectorScheme = "ConfigVaultSelector";

    /// <summary>Defaults when <c>ConfigVault:Permissions</c> is not configured.</summary>
    private static readonly Dictionary<string, string[]> DefaultPermissions = new()
    {
        [VaultPermissions.Read] = ["Admin"],
        [VaultPermissions.Manage] = ["Admin"],
        [VaultPermissions.RotateSecrets] = ["Admin"],
        [VaultPermissions.RevokeTokens] = ["Admin"],
    };

    public static WebApplicationBuilder UseConfigVault(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var connectionString = builder.Configuration.GetConnectionString(VaultContext.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                $"ConnectionStrings:{VaultContext.ConnectionStringName} must be configured outside the vault (User Secrets / environment).");

        var catalog = builder.Configuration.GetSection(VaultCatalog.SectionName).Get<VaultCatalog>() ?? new VaultCatalog();
        catalog.Validate();
        builder.Services.AddSingleton(catalog);

        AddEncryption(builder);

        builder.Services
            .WithConfigVaultApplication()
            .WithConfigVaultInfrastructure(connectionString)
            .UseConfigVaultApi();

        // Audit events go Outbox -> Azure Service Bus topic (ServiceBus:TopicName), never through Akka.
        builder.Services.WithAzureServiceBusMessaging(builder.Configuration);
        builder.Services.AddOutboxDispatcher();
        builder.Services.AddHostedService<VaultExpiryAlertWorker>();

        builder.Services.AddApiVersioning(options =>
        {
            options.DefaultApiVersion = new ApiVersion(1, 0);
            options.AssumeDefaultVersionWhenUnspecified = true;
        }).AddMvc();

        AddSecurity(builder);
        return builder;
    }

    /// <summary>
    /// Creates the missing certificates before serving. A failure is logged, not thrown: every service depends on the vault.
    /// </summary>
    public static async Task GenerateMissingCertificatesAsync(this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<IVaultOperatorService>()
                .GenerateMissingCertificatesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ConfigVault")
                .LogError(e, "The missing certificates could not be generated.");
        }
    }

    /// <summary>Operator command <c>--vault-provision</c>: reads the installer JSON file and prints the new tokens once.</summary>
    public static async Task ProvisionConfigVaultAsync(this IServiceProvider services, string file, TextWriter output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);

        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(
                await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false))
            ?? throw new InvalidOperationException("The provisioning file must be a JSON object of secret name -> value.");

        await using var scope = services.CreateAsyncScope();
        var issued = await scope.ServiceProvider.GetRequiredService<IVaultProvisioningService>()
            .ProvisionAsync(values, cancellationToken).ConfigureAwait(false);

        // Deliberate one-time operator output (after commit); never sent to the application logger.
        foreach (var token in issued)
            await output.WriteLineAsync($"{token.Service}: {token.Token}").ConfigureAwait(false);
    }

    /// <summary>
    /// Operator commands on a provisioned vault (no portal needed):
    /// <c>--vault-set-secret &lt;name&gt;</c> (value read from standard input),
    /// <c>--vault-copy-secret &lt;source&gt; &lt;target&gt;</c> and
    /// <c>--vault-issue-token &lt;service&gt; [days]</c>, which writes only the token to <paramref name="output"/> so it can
    /// be piped into the AppHost user secrets without being displayed.
    /// </summary>
    public static async Task RunVaultOperatorCommandAsync(this IServiceProvider services, string[] args, TextReader input,
        TextWriter output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        string Arg(int index) => args.Length > index && !string.IsNullOrWhiteSpace(args[index])
            ? args[index]
            : throw new ArgumentException($"Usage: {args[0]} needs argument #{index}.");

        await using var scope = services.CreateAsyncScope();
        var vault = scope.ServiceProvider.GetRequiredService<IVaultOperatorService>();

        switch (args[0])
        {
            case "--vault-set-secret":
                var value = (await input.ReadToEndAsync(cancellationToken).ConfigureAwait(false)).TrimEnd('\r', '\n');
                await vault.SetSecretAsync(Arg(1), value, cancellationToken).ConfigureAwait(false);
                break;
            case "--vault-copy-secret":
                await vault.CopySecretAsync(Arg(1), Arg(2), cancellationToken).ConfigureAwait(false);
                break;
            case "--vault-issue-token":
                var days = args.Length > 2 ? int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 90;
                var issued = await vault.IssueTokenAsync(Arg(1), TimeSpan.FromDays(days), cancellationToken).ConfigureAwait(false);
                // Deliberate one-time operator output; never sent to the application logger.
                await output.WriteAsync(issued.Token).ConfigureAwait(false);
                break;
            default:
                throw new ArgumentException($"Unknown vault command '{args[0]}'.");
        }
    }

    private static void AddEncryption(WebApplicationBuilder builder)
    {
        var certificate = LoadCertificate(builder);
        builder.Services.AddSingleton(certificate);
        builder.Services.AddDataProtection()
            .SetApplicationName("Andor.ConfigVault")
            .PersistKeysToFileSystem(new DirectoryInfo(RequiredPath(builder, "KeyRingPath")))
            .ProtectKeysWithCertificate(certificate)
            .UnprotectKeysWithAnyCertificate(certificate)
            // Keys are never deleted; values encrypted with older keys stay readable.
            .SetDefaultKeyLifetime(TimeSpan.FromDays(90));
    }

    private static void AddSecurity(WebApplicationBuilder builder)
    {
        // Administration: Identity access tokens (OpenIddict validation, default scheme).
        builder.Services.ConfigureJwt(builder.Configuration);

        // Services: opaque reader tokens issued by the vault itself. The selector keeps cv1 tokens away from OpenIddict,
        // so bootstrap never depends on Identity being up (the vault starts before Identity).
        builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = SelectorScheme;
                options.DefaultChallengeScheme = SelectorScheme;
            })
            .AddPolicyScheme(SelectorScheme, SelectorScheme, options => options.ForwardDefaultSelector = context =>
                context.Request.Headers.Authorization.ToString().StartsWith("Bearer cv1.", StringComparison.Ordinal)
                    ? VaultPermissions.ReaderScheme
                    : OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, VaultReaderAuthenticationHandler>(VaultPermissions.ReaderScheme, _ => { });

        var configured = builder.Configuration.GetSection(PermissionsSection).Get<Dictionary<string, string[]>>();
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(VaultPermissions.ReaderPolicy, policy => policy
                .AddAuthenticationSchemes(VaultPermissions.ReaderScheme)
                .RequireAuthenticatedUser());

            foreach (var permission in VaultPermissions.All)
            {
                var groups = configured?.GetValueOrDefault(permission) ?? DefaultPermissions[permission];
                options.AddPolicy(permission, policy => policy
                    .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => context.User.HasScope(VaultPermissions.Scope) && IsInAnyGroup(context.User, groups)));
            }
        });
    }

    private static bool IsInAnyGroup(ClaimsPrincipal user, IReadOnlyCollection<string> groups)
        => user.Claims.Any(c => (c.Type == OpenIddictConstants.Claims.Role || c.Type == ClaimTypes.Role)
            && groups.Contains(c.Value, StringComparer.OrdinalIgnoreCase));

    private static X509Certificate2 LoadCertificate(WebApplicationBuilder builder)
    {
        var certificate = X509Certificate2.CreateFromPemFile(RequiredPath(builder, "CertificatePath"), RequiredPath(builder, "PrivateKeyPath"));
        using var rsa = certificate.GetRSAPrivateKey();
        if (rsa is null || rsa.KeySize < 3072
            || certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow || certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
        {
            certificate.Dispose();
            throw new InvalidOperationException(
                "ConfigVault requires a currently valid RSA certificate with an accessible private key of at least 3072 bits.");
        }

        return certificate;
    }

    private static string RequiredPath(WebApplicationBuilder builder, string name)
    {
        var value = builder.Configuration[$"ConfigVault:Encryption:{name}"];
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException(
                $"ConfigVault:Encryption:{name} must be provisioned (see build/New-ConfigVaultEncryptionCertificate.ps1).");

        return Path.GetFullPath(value, builder.Environment.ContentRootPath);
    }
}
