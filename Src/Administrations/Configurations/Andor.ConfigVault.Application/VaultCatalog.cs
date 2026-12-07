using System.Data.Common;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;

namespace Andor.ConfigVault.Application;

/// <summary>
/// Installer-owned list of consumer services and secret definitions (<c>ConfigVault:Catalog</c>). Secrets cannot be
/// created or removed from the portal; the portal sets values and changes the assignments of declared secrets.
/// </summary>
public sealed class VaultCatalog
{
    public const string SectionName = "ConfigVault:Catalog";

    public List<VaultServiceDefinition> Services { get; set; } = [];

    public List<VaultSecretDefinition> Secrets { get; set; } = [];

    public VaultSecretDefinition? FindSecret(string name) => Secrets.Find(s => s.Name == name);

    public bool HasService(string id) => Services.Exists(s => s.Id == id);

    /// <summary>Fails startup on duplicate or invalid names, unknown services or conflicting keys.</summary>
    public void Validate()
    {
        var problems = new List<string>();

        if (Services.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != Services.Count)
            problems.Add("duplicate service ids");
        if (Secrets.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count() != Secrets.Count)
            problems.Add("duplicate secret names");
        problems.AddRange(Services.Where(s => !VaultNames.IsValidName(s.Id)).Select(s => $"invalid service id '{s.Id}'"));

        foreach (var secret in Secrets)
        {
            if (!VaultNames.IsValidName(secret.Name))
                problems.Add($"invalid secret name '{secret.Name}'");
            if (!VaultSecretKinds.All.Contains(secret.Kind))
                problems.Add($"secret '{secret.Name}' has unknown kind '{secret.Kind}'");
            if (!HasValidCertificateUsage(secret))
                problems.Add($"secret '{secret.Name}' has an invalid certificate usage");
            if (secret.Grants.Select(g => g.Service).Distinct(StringComparer.Ordinal).Count() != secret.Grants.Count)
                problems.Add($"secret '{secret.Name}' assigns a service twice");
            problems.AddRange(secret.Grants.Where(g => !HasService(g.Service) || !VaultNames.IsValidKey(g.ConfigurationKey))
                .Select(g => $"secret '{secret.Name}' has an invalid grant '{g.Service}' -> '{g.ConfigurationKey}'"));
        }

        problems.AddRange(Secrets.SelectMany(s => s.Grants).GroupBy(g => g.Service)
            .Where(g => g.Count() > VaultNames.MaxAssignmentsPerService
                || g.Select(a => a.ConfigurationKey).Distinct(StringComparer.OrdinalIgnoreCase).Count() != g.Count())
            .Select(g => $"service '{g.Key}' receives the same configuration key twice or more than 100 keys"));

        if (problems.Count > 0)
            throw new InvalidOperationException("Invalid ConfigVault catalog: " + string.Join("; ", problems) + ".");
    }

    private static bool HasValidCertificateUsage(VaultSecretDefinition secret)
        => secret.CertificateUsage is null || (secret.Kind == VaultSecretKinds.Certificate
            && secret.CertificateUsage is VaultCertificates.Signing or VaultCertificates.Encryption);

    /// <summary>Checks a value against its kind. Values are never logged or echoed back.</summary>
    public static bool IsValidValue(string kind, string? value)
    {
        if (value is null || value.Length is < 1 or > VaultNames.MaxValueLength || string.IsNullOrWhiteSpace(value)
            || value.Contains("REPLACE_WITH", StringComparison.OrdinalIgnoreCase))
            return false;

        return kind switch
        {
            VaultSecretKinds.Text => true,
            VaultSecretKinds.ClientSecret => value.Length >= 32 && !value.Any(char.IsControl),
            VaultSecretKinds.ConnectionString => HasAnyKey(value, "Server", "Data Source", "Address", "Addr", "Network Address"),
            VaultSecretKinds.ServiceBus => HasAnyKey(value, "Endpoint") && HasAnyKey(value, "SharedAccessKey", "SharedAccessSignature")
                && Parse(value)?["Endpoint"]?.ToString()?.StartsWith("sb://", StringComparison.OrdinalIgnoreCase) == true,
            VaultSecretKinds.Certificate => VaultCertificates.ExpiryOf(value) > DateTime.UtcNow,
            _ => false,
        };
    }

    private static bool HasAnyKey(string value, params string[] keys)
        => Parse(value) is { } builder && keys.Any(k => builder.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v?.ToString()));

    private static DbConnectionStringBuilder? Parse(string value)
    {
        try
        {
            return new DbConnectionStringBuilder { ConnectionString = value };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
