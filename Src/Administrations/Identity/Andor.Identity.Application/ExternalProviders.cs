using Andor.Identity.Domain;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Andor.Identity.Application;

/// <summary>An OpenID Connect provider from the <c>ExternalProviders</c> configuration section.</summary>
public sealed record ExternalProviderConfiguration(
    string Key, string Name, string Authority, string ClientId, string ClientSecret, string GroupClaim);

/// <summary>
/// External OpenID Connect sign-in. Providers are configured under <c>ExternalProviders:{key}</c>
/// (Name, Authority, ClientId, ClientSecret, GroupClaim) and enabled by an administrator.
/// </summary>
public static class ExternalProviders
{
    public const string SectionName = "ExternalProviders";

    public static IReadOnlyList<ExternalProviderConfiguration> List(IConfiguration configuration)
        => configuration.GetSection(SectionName).GetChildren()
            .Select(section => new ExternalProviderConfiguration(
                section.Key,
                section["Name"] ?? section.Key,
                section["Authority"] ?? "",
                section["ClientId"] ?? "",
                section["ClientSecret"] ?? "",
                section["GroupClaim"] ?? "groups"))
            .ToArray();

    public static ExternalProviderConfiguration? Find(IConfiguration configuration, string? provider)
        => List(configuration).FirstOrDefault(item => string.Equals(item.Key, provider, StringComparison.Ordinal));

    public static string Scheme(string provider) => $"External.{provider}";

    public static AuthenticationBuilder AddExternalProviders(this AuthenticationBuilder authentication, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(authentication);
        foreach (var provider in List(configuration))
        {
            Validate(provider);
            authentication.AddOpenIdConnect(Scheme(provider.Key), provider.Name, options =>
            {
                options.Authority = provider.Authority;
                options.ClientId = provider.ClientId;
                options.ClientSecret = provider.ClientSecret;
                options.CallbackPath = $"/signin-external/{provider.Key}";
                options.SignInScheme = AccountAuthentication.SessionScheme;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.MapInboundClaims = false;
                options.Scope.Add("email");
                options.Scope.Add("profile");
                options.Events.OnTicketReceived = context => CompleteSignInAsync(context, provider);
                options.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    context.Response.Redirect(LoginErrorUrl(context.Properties?.RedirectUri));
                    return Task.CompletedTask;
                };
            });
        }

        return authentication;
    }

    internal static void Validate(ExternalProviderConfiguration provider)
    {
        if (provider.Key.Length is 0 or > 64
            || !provider.Key.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            || !Uri.TryCreate(provider.Authority, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
            || string.IsNullOrWhiteSpace(provider.ClientId)
            || string.IsNullOrWhiteSpace(provider.ClientSecret))
        {
            throw new InvalidOperationException($"Invalid external provider configuration for '{provider.Key}'.");
        }
    }

    private static async Task CompleteSignInAsync(TicketReceivedContext context, ExternalProviderConfiguration provider)
    {
        context.HandleResponse();
        var principal = context.Principal;
        var groups = principal?.FindAll(provider.GroupClaim).Select(claim => claim.Value).ToArray() ?? [];
        var service = context.HttpContext.RequestServices.GetRequiredService<ExternalSignInService>();
        var user = await service.SignInAsync(
            provider.Key,
            principal?.FindFirstValue("iss"),
            principal?.FindFirstValue("sub"),
            groups,
            principal?.FindFirstValue("name"),
            principal?.FindFirstValue("email"),
            context.HttpContext.RequestAborted);

        var returnUrl = context.ReturnUri;
        if (user is null)
        {
            context.Response.Redirect(LoginErrorUrl(returnUrl));
            return;
        }

        await context.HttpContext.SignInAsync(
            AccountAuthentication.SessionScheme,
            AccountAuthentication.CreateSessionPrincipal(user, mfaVerified: false, authenticationMethod: "ext"),
            new AuthenticationProperties { IsPersistent = false });
        context.Response.Redirect(IsLocal(returnUrl) ? returnUrl! : "/");
    }

    private static string LoginErrorUrl(string? returnUrl)
        => IsLocal(returnUrl)
            ? $"/account/login?externalError=true&returnUrl={Uri.EscapeDataString(returnUrl!)}"
            : "/account/login?externalError=true";

    public static bool IsLocal(string? url)
        => !string.IsNullOrEmpty(url)
            && url[0] == '/'
            && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));
}

/// <summary>Resolves the local account of an external identity through the provider's group mappings.</summary>
public sealed class ExternalSignInService(IIdentityDbContext db, IOptions<AccountOptions> options, TimeProvider timeProvider)
{
    private const int MaximumGroups = 100;
    private const int MaximumGroupLength = 256;

    public Task<bool> IsEnabledAsync(string provider, CancellationToken cancellationToken)
        => db.ExternalProviderStates.AnyAsync(state => state.Provider == provider && state.Enabled, cancellationToken);

    public async Task<IReadOnlyList<string>> EnabledProvidersAsync(CancellationToken cancellationToken)
        => await db.ExternalProviderStates.AsNoTracking()
            .Where(state => state.Enabled)
            .Select(state => state.Provider)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Returns the signed-in account, or null when the provider is disabled, no mapping matches, the mapping targets an
    /// administrator group (administrators must use a local account with MFA) or the account is disabled or locked.
    /// </summary>
    public async Task<ApplicationUser?> SignInAsync(
        string provider,
        string? issuer,
        string? subject,
        IReadOnlyCollection<string> groups,
        string? name,
        string? email,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject)
            || !await IsEnabledAsync(provider, cancellationToken))
            return null;

        var claimed = groups
            .Where(group => group.Length is > 0 and <= MaximumGroupLength)
            .Distinct(StringComparer.Ordinal)
            .Take(MaximumGroups)
            .ToArray();
        var mapping = await db.ExternalGroupMappings.AsNoTracking()
            .Where(item => item.Provider == provider && claimed.Contains(item.ExternalGroup))
            .OrderBy(item => item.Priority)
            .ThenBy(item => item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (mapping is null || options.Value.IsAdministratorGroup(mapping.AndorGroup))
            return null;

        var key = ExternalKey(provider, issuer, subject);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = await db.Users.SingleOrDefaultAsync(item => item.ExternalKey == key, cancellationToken);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = $"external-{key}",
                PasswordHash = string.Empty,
                Group = mapping.AndorGroup,
                ExternalProvider = provider,
                ExternalKey = key,
                CreatedAt = now,
            };
            db.Users.Add(user);
        }
        else if (!user.Enabled || user.IsLockedOut(now))
        {
            return null;
        }
        else if (!string.Equals(user.Group, mapping.AndorGroup, StringComparison.Ordinal))
        {
            user.Group = mapping.AndorGroup;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        user.FullName = Truncate(name, 256) ?? user.FullName;
        user.Email = Truncate(email, 254) ?? user.Email;
        user.LastSignInAt = now;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return null;
        }

        return user;
    }

    /// <summary>Ends the sessions of every account of <paramref name="provider"/>, e.g. after its mappings changed.</summary>
    public async Task<int> RevokeSessionsAsync(string provider, CancellationToken cancellationToken)
    {
        var users = await db.Users.Where(user => user.ExternalProvider == provider).ToListAsync(cancellationToken);
        foreach (var user in users)
            user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(cancellationToken);
        return users.Count;
    }

    public static string ExternalKey(string provider, string issuer, string subject)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new[] { provider, issuer, subject }))));

    private static string? Truncate(string? value, int length)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is var trimmed && trimmed.Length > length ? trimmed[..length] : value.Trim();
}
