using Andor.Identity.Domain;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Andor.Identity.Application;

/// <summary>An OpenID Connect provider stored in the database, with its client secret already decrypted.</summary>
public sealed record ExternalProviderConfiguration(
    string Key, string Name, string Authority, string ClientId, string ClientSecret, string GroupClaim);

/// <summary>
/// External OpenID Connect sign-in. Providers are created in the administration portal, stored in the database
/// and enabled by an administrator.
/// </summary>
public static class ExternalProviders
{
    internal const string IssuerItem = "andor.external.issuer";

    internal const string SchemePrefix = "External.";

    public static string Scheme(string provider) => SchemePrefix + provider;

    public static AuthenticationBuilder AddExternalProviders(this AuthenticationBuilder authentication)
    {
        ArgumentNullException.ThrowIfNull(authentication);

        // Providers live in the database; their schemes are added at runtime.
        _ = authentication.Services.AddExternalProviderStore();
        return authentication;
    }

    /// <summary>The OpenID Connect options of a provider, used for every provider.</summary>
    internal static void ConfigureOptions(OpenIdConnectOptions options, ExternalProviderConfiguration provider)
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
        // The OpenID Connect handler removes the "iss" claim from the principal, so the validated issuer is
        // captured here and travels to OnTicketReceived in the authentication properties.
        options.Events.OnTokenValidated = context =>
        {
            if (context.SecurityToken?.Issuer is { Length: > 0 } issuer && context.Properties is not null)
                context.Properties.Items[IssuerItem] = issuer;
            return Task.CompletedTask;
        };
        options.Events.OnTicketReceived = context => CompleteSignInAsync(context, provider);
        options.Events.OnRemoteFailure = context =>
        {
            context.HandleResponse();
            context.Response.Redirect(LoginErrorUrl(context.Properties?.RedirectUri));
            return Task.CompletedTask;
        };
    }

    /// <summary>Stable error codes for everything wrong with <paramref name="provider"/>; empty when it is valid.</summary>
    public static IReadOnlyList<string> Problems(ExternalProviderConfiguration provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var problems = new List<string>();
        if (provider.Key.Length is 0 or > 64
            || !provider.Key.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'))
            problems.Add(AccountErrors.InvalidProviderKey);

        if (!IsValidAuthority(provider.Authority))
            problems.Add(AccountErrors.InvalidProviderAuthority);

        if (string.IsNullOrWhiteSpace(provider.Name) || provider.Name.Length > 128
            || string.IsNullOrWhiteSpace(provider.ClientId) || provider.ClientId.Length > 256
            || string.IsNullOrWhiteSpace(provider.GroupClaim) || provider.GroupClaim.Length > 64)
            problems.Add(AccountErrors.InvalidProviderField);

        if (string.IsNullOrWhiteSpace(provider.ClientSecret) || provider.ClientSecret.Length > 1024)
            problems.Add(AccountErrors.ProviderSecretRequired);

        return problems;
    }

    internal static bool IsValidAuthority(string authority)
        => authority.Length <= 512
            && Uri.TryCreate(authority, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
            && !IsMultiTenantAuthority(uri)
            && !IsUnsafeAddress(uri);

    /// <summary>
    /// The identity service fetches the provider's metadata itself, so an authority that is a literal link-local or
    /// unspecified address (for example the cloud metadata endpoint 169.254.169.254) is refused.
    /// </summary>
    private static bool IsUnsafeAddress(Uri authority)
        => System.Net.IPAddress.TryParse(authority.Host.Trim('[', ']'), out var address) && IsUnsafeAddress(address);

    /// <summary>Link-local (cloud metadata) and unspecified addresses are never a valid provider target.</summary>
    internal static bool IsUnsafeAddress(System.Net.IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return address.Equals(System.Net.IPAddress.Any) || address.Equals(System.Net.IPAddress.IPv6Any)
            || address.IsIPv6LinkLocal
            || (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && address.GetAddressBytes() is [169, 254, ..]);
    }

    /// <summary>
    /// Microsoft's shared authorities (common, organizations, consumers) accept accounts of any tenant. Administrators
    /// must come from one tenant, so the authority has to name it: https://login.microsoftonline.com/{tenant-id}/v2.0.
    /// </summary>
    private static bool IsMultiTenantAuthority(Uri authority)
        => authority.Host.EndsWith("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase)
            && authority.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => segment.ToLowerInvariant() is "common" or "organizations" or "consumers");

    private static async Task CompleteSignInAsync(TicketReceivedContext context, ExternalProviderConfiguration provider)
    {
        context.HandleResponse();
        var principal = context.Principal;
        var groups = principal?.FindAll(provider.GroupClaim).Select(claim => claim.Value).ToArray() ?? [];
        var service = context.HttpContext.RequestServices.GetRequiredService<ExternalSignInService>();
        var user = await service.SignInAsync(
            provider.Key,
            context.Properties?.Items.TryGetValue(IssuerItem, out var issuer) == true ? issuer : principal?.FindFirstValue("iss"),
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
public sealed class ExternalSignInService(IIdentityDbContext db, TimeProvider timeProvider, IAuditEventPublisher? audit = null)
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
    /// Returns the signed-in account, or null when the provider is disabled, no mapping matches or the account is
    /// disabled or locked. Every matching mapping applies, including mappings to an administrator group: those can
    /// only be created by an authorized administrator, and the group of the external account is re-evaluated at each
    /// sign-in. The account is linked by provider, issuer and subject only, never by e-mail.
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
        var user = await SignInCoreAsync(provider, issuer, subject, groups, name, email, cancellationToken);
        if (audit is not null)
        {
            // The external subject, e-mail and claimed groups are not stored: the trail only says who got in, or that a sign-in was refused.
            await audit.PublishAsync(
                new AuditRecord(
                    AuditCategories.Authentication,
                    user is null ? AuditActions.ExternalSignInDenied : AuditActions.ExternalSignInSucceeded,
                    user is null ? AuditOutcomes.Denied : AuditOutcomes.Success,
                    user?.Id,
                    user?.UserName,
                    AuditTargets.ExternalProvider,
                    provider,
                    provider),
                cancellationToken);
        }

        return user;
    }

    private async Task<ApplicationUser?> SignInCoreAsync(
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
        var mappings = await db.ExternalGroupMappings.AsNoTracking()
            .Where(item => item.Provider == provider && claimed.Contains(item.ExternalGroup))
            .OrderBy(item => item.Priority)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);
        if (mappings.Count == 0)
            return null;

        // The lowest priority picks the primary group shown by single-group screens; all mappings grant membership.
        var primary = mappings[0].AndorGroup;
        var mapped = mappings.Select(item => item.AndorGroup).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var source = UserGroupSources.External(provider);

        var key = ExternalKey(provider, issuer, subject);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = await db.Users.Include(item => item.Memberships)
            .SingleOrDefaultAsync(item => item.ExternalKey == key, cancellationToken);
        if (user is null)
        {
            user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = $"external-{key}",
                PasswordHash = string.Empty,
                Group = primary,
                ExternalProvider = provider,
                ExternalKey = key,
                CreatedAt = now,
            };
            _ = user.AddMembership(IdentityGroups.Users, UserGroupSources.System, now);
            foreach (var group in mapped)
                _ = user.AddMembership(group, source, now);
            db.Users.Add(user);
        }
        else if (!user.Enabled || user.IsLockedOut(now))
        {
            return null;
        }
        else if (Synchronize(user, primary, mapped, source, now))
        {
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

    /// <summary>
    /// Aligns the memberships owned by this provider with the current mappings. Memberships granted by other sources
    /// (<c>Users</c>, administrator assignments) are never touched. Returns whether the groups of the account changed.
    /// </summary>
    private bool Synchronize(ApplicationUser user, string primary, string[] mapped, string source, DateTime now)
    {
        var changed = false;
        foreach (var stale in user.Memberships
                     .Where(item => item.Source == source && !mapped.Contains(item.Group, StringComparer.OrdinalIgnoreCase))
                     .ToArray())
        {
            _ = user.Memberships.Remove(stale);
            db.UserGroups.Remove(stale);
            changed = true;
        }

        foreach (var group in mapped)
            changed |= user.AddMembership(group, source, now);

        if (!string.Equals(user.Group, primary, StringComparison.Ordinal))
        {
            user.Group = primary;
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Dry run of the sign-in mapping: which rules the claimed groups would match, the main group and the groups granted.
    /// It runs the same query as the sign-in, so it follows the database comparison rules; nothing is changed.
    /// </summary>
    public async Task<ExternalMappingPreview> PreviewMappingAsync(
        string provider, IReadOnlyCollection<string> groups, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var claimed = groups
            .Where(group => group.Length is > 0 and <= MaximumGroupLength)
            .Distinct(StringComparer.Ordinal)
            .Take(MaximumGroups)
            .ToArray();
        var all = await db.ExternalGroupMappings.AsNoTracking()
            .Where(item => item.Provider == provider)
            .OrderBy(item => item.Priority)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var matchedIds = (await db.ExternalGroupMappings.AsNoTracking()
                .Where(item => item.Provider == provider && claimed.Contains(item.ExternalGroup))
                .Select(item => item.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var trace = all
            .Select(item => new ExternalMappingTraceStep(item.ExternalGroup, item.AndorGroup, item.Priority, matchedIds.Contains(item.Id)))
            .ToArray();
        var matched = trace.Where(step => step.Matched).ToArray();
        return new ExternalMappingPreview(
            matched.Length > 0,
            matched.Length > 0 ? matched[0].AndorGroup : null,
            matched.Select(step => step.AndorGroup).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            trace);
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
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > length ? trimmed[..length] : trimmed;
    }
}
