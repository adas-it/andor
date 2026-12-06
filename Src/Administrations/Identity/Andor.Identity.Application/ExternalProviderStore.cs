using System.Security.Cryptography;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Andor.Identity.Application;

/// <summary>A provider as the administration portal lists it. The client secret is never part of it.</summary>
public sealed record ExternalProviderItem(
    string Key, string Name, string Authority, string ClientId, string GroupClaim, bool Enabled);

/// <summary>The fields an administrator submits. A blank secret on update keeps the stored one.</summary>
public sealed record ExternalProviderInput(
    string? Key, string? Name, string? Authority, string? ClientId, string? ClientSecret, string? GroupClaim);

/// <summary>
/// Every external provider known to this instance, as stored in the database. Each provider gets its
/// OpenID Connect scheme at runtime, so creating, changing or deleting one needs no restart. With several identity
/// instances, the others pick a change up at their next restart (or <see cref="RefreshAsync"/>).
/// </summary>
public sealed class ExternalProviderRegistry(
    IDataProtectionProvider dataProtection,
    IAuthenticationSchemeProvider schemes,
    IOptionsMonitorCache<OpenIdConnectOptions> optionsCache,
    IServiceScopeFactory scopes,
    ILogger<ExternalProviderRegistry> logger)
{
    private readonly IDataProtector protector = dataProtection.CreateProtector("Andor.Identity.ExternalProviderSecret.v1");
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile IReadOnlyDictionary<string, ExternalProviderConfiguration> database
        = new Dictionary<string, ExternalProviderConfiguration>(StringComparer.Ordinal);
    private IReadOnlyCollection<string> registered = [];

    public IReadOnlyList<ExternalProviderConfiguration> GetAll() => database.Values.ToArray();

    public ExternalProviderConfiguration? Find(string? key)
        => string.IsNullOrEmpty(key) ? null : FindDatabase(key);

    internal ExternalProviderConfiguration? FindDatabase(string key)
        => database.TryGetValue(key, out var provider) ? provider : null;

    internal string Protect(string secret) => protector.Protect(secret);

    /// <summary>Reloads the database providers and brings their authentication schemes in line.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<IIdentityDbContext>();
            var rows = await db.ExternalProviderDefinitions.AsNoTracking().ToListAsync(cancellationToken);
            var next = new Dictionary<string, ExternalProviderConfiguration>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                string secret;
                try
                {
                    secret = protector.Unprotect(row.ProtectedClientSecret);
                }
                catch (CryptographicException exception)
                {
                    logger.LogError(exception, "The client secret of external provider '{Provider}' cannot be decrypted; the provider is skipped.", row.Key);
                    continue;
                }

                var provider = new ExternalProviderConfiguration(row.Key, row.Name, row.Authority, row.ClientId, secret, row.GroupClaim);
                if (ExternalProviders.Problems(provider).Count > 0)
                {
                    logger.LogWarning("External provider '{Provider}' in the database is invalid and is skipped.", row.Key);
                    continue;
                }

                next[row.Key] = provider;
            }

            database = next;
            await ApplySchemesAsync(next);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    private async Task ApplySchemesAsync(IReadOnlyDictionary<string, ExternalProviderConfiguration> next)
    {
        foreach (var key in registered.Union(next.Keys, StringComparer.Ordinal).ToArray())
        {
            var scheme = ExternalProviders.Scheme(key);
            _ = optionsCache.TryRemove(scheme); // rebuilt, with the new settings, on the next request
            if (registered.Contains(key) && await schemes.GetSchemeAsync(scheme) is not null)
                schemes.RemoveScheme(scheme);
            if (next.TryGetValue(key, out var provider))
                schemes.AddScheme(new AuthenticationScheme(scheme, provider.Name, typeof(OpenIdConnectHandler)));
        }

        registered = next.Keys.ToArray();
    }
}

/// <summary>Supplies the OpenID Connect options of portal-created providers when their scheme is first used.</summary>
internal sealed class ExternalProviderOptionsConfigurator(ExternalProviderRegistry registry) : IConfigureNamedOptions<OpenIdConnectOptions>
{
    public void Configure(string? name, OpenIdConnectOptions options)
    {
        if (name is null || !name.StartsWith(ExternalProviders.SchemePrefix, StringComparison.Ordinal))
            return;

        if (registry.FindDatabase(name[ExternalProviders.SchemePrefix.Length..]) is { } provider)
            ExternalProviders.ConfigureOptions(options, provider);
    }

    public void Configure(OpenIdConnectOptions options)
    {
    }
}

/// <summary>Creates, changes and deletes the providers stored in the database. Every provider starts disabled.</summary>
public sealed class ExternalProviderStore(IIdentityDbContext db, ExternalProviderRegistry registry, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<ExternalProviderItem>> ListAsync(CancellationToken cancellationToken)
    {
        var enabled = await db.ExternalProviderStates.AsNoTracking()
            .Where(state => state.Enabled).Select(state => state.Provider).ToListAsync(cancellationToken);
        return registry.GetAll()
            .Select(provider => new ExternalProviderItem(
                provider.Key, provider.Name, provider.Authority, provider.ClientId, provider.GroupClaim,
                enabled.Contains(provider.Key)))
            .ToArray();
    }

    public async Task<AccountResult> CreateAsync(ExternalProviderInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var candidate = Candidate(input, input.Key?.Trim() ?? "", input.ClientSecret);
        var problems = ExternalProviders.Problems(candidate);
        if (problems.Count > 0)
            return AccountResult.Invalid(problems);

        if (await db.ExternalProviderDefinitions.AnyAsync(item => item.Key == candidate.Key, cancellationToken))
            return AccountResult.Conflict(AccountErrors.ProviderKeyTaken);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        db.ExternalProviderDefinitions.Add(new ExternalProviderDefinition
        {
            Key = candidate.Key,
            Name = candidate.Name,
            Authority = candidate.Authority,
            ClientId = candidate.ClientId,
            ProtectedClientSecret = registry.Protect(candidate.ClientSecret),
            GroupClaim = candidate.GroupClaim,
            CreatedAt = now,
            UpdatedAt = now,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return AccountResult.Conflict(AccountErrors.ProviderKeyTaken);
        }

        await registry.RefreshAsync(cancellationToken);
        return AccountResult.Ok;
    }

    public async Task<AccountResult> UpdateAsync(string key, ExternalProviderInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var entity = await db.ExternalProviderDefinitions.SingleOrDefaultAsync(item => item.Key == key, cancellationToken);
        if (entity is null)
            return new AccountResult(AccountOutcome.NotFound, [AccountErrors.ProviderNotFound]);

        var newSecret = string.IsNullOrWhiteSpace(input.ClientSecret) ? null : input.ClientSecret;
        var candidate = Candidate(input, key, newSecret ?? "unchanged");
        var problems = ExternalProviders.Problems(candidate);
        if (problems.Count > 0)
            return AccountResult.Invalid(problems);

        entity.Name = candidate.Name;
        entity.Authority = candidate.Authority;
        entity.ClientId = candidate.ClientId;
        entity.GroupClaim = candidate.GroupClaim;
        if (newSecret is not null)
            entity.ProtectedClientSecret = registry.Protect(newSecret);
        entity.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);

        await registry.RefreshAsync(cancellationToken);
        return AccountResult.Ok;
    }

    /// <summary>Deletes the provider with its enabled state and group mappings. Accounts linked to it are kept.</summary>
    public async Task<AccountResult> DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var entity = await db.ExternalProviderDefinitions.SingleOrDefaultAsync(item => item.Key == key, cancellationToken);
        if (entity is null)
            return new AccountResult(AccountOutcome.NotFound, [AccountErrors.ProviderNotFound]);

        db.ExternalGroupMappings.RemoveRange(await db.ExternalGroupMappings.Where(item => item.Provider == key).ToListAsync(cancellationToken));
        db.ExternalProviderStates.RemoveRange(await db.ExternalProviderStates.Where(item => item.Provider == key).ToListAsync(cancellationToken));
        db.ExternalProviderDefinitions.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);

        await registry.RefreshAsync(cancellationToken);
        return AccountResult.Ok;
    }

    private static ExternalProviderConfiguration Candidate(ExternalProviderInput input, string key, string? secret)
        => new(
            key,
            input.Name?.Trim() ?? "",
            input.Authority?.Trim() ?? "",
            input.ClientId?.Trim() ?? "",
            secret ?? "",
            string.IsNullOrWhiteSpace(input.GroupClaim) ? "groups" : input.GroupClaim.Trim());
}

public static class ExternalProviderServiceCollectionExtensions
{
    internal static IServiceCollection AddExternalProviderStore(this IServiceCollection services)
    {
        services.TryAddSingleton<ExternalProviderRegistry>();
        services.TryAddTransient<OpenIdConnectHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<OpenIdConnectOptions>, OpenIdConnectPostConfigureOptions>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<OpenIdConnectOptions>, ExternalProviderOptionsConfigurator>());
        services.TryAddScoped<ExternalProviderStore>();
        _ = ExternalProviderDiagnostics.AddExternalProviderDiagnostics(services);
        return services;
    }
}
