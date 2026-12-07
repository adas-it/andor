using System.ComponentModel.DataAnnotations;

namespace Andor.ConfigVault.Contracts;

/// <summary>Permissions, scope and schemes of the ConfigVault API.</summary>
public static class VaultPermissions
{
    /// <summary>OAuth2 scope the administration portal requests to call the management API.</summary>
    public const string Scope = "configvault.admin";

    /// <summary>Metadata only: catalog, versions, assignments and token history. Never values.</summary>
    public const string Read = "configvault:read";

    /// <summary>Change which services receive a secret and issue service tokens.</summary>
    public const string Manage = "configvault:manage";

    /// <summary>Write a new (write-only) secret value.</summary>
    public const string RotateSecrets = "configvault:secrets:rotate";

    /// <summary>Revoke a service token immediately.</summary>
    public const string RevokeTokens = "configvault:tokens:revoke";

    /// <summary>Authentication scheme of the service reader tokens (<c>cv1.*</c>).</summary>
    public const string ReaderScheme = "ConfigVault";

    /// <summary>Policy of the bootstrap route: reader scheme only, never the Identity (OpenIddict) default policy.</summary>
    public const string ReaderPolicy = "configvault:reader";

    public static IReadOnlyList<string> All { get; } = [Read, Manage, RotateSecrets, RevokeTokens];
}

/// <summary>Secret kinds validated on write.</summary>
public static class VaultSecretKinds
{
    public const string Text = "text";

    /// <summary>OAuth client secret: at least 32 characters, no control characters, no REPLACE placeholder.</summary>
    public const string ClientSecret = "client-secret";

    /// <summary>SQL Server connection string with a data source.</summary>
    public const string ConnectionString = "connection-string";

    /// <summary>Azure Service Bus connection string (Endpoint=sb://...;SharedAccessKey...).</summary>
    public const string ServiceBus = "servicebus";

    /// <summary>Base64 of a PKCS#12 file without password, with its private key. The vault records when it expires.</summary>
    public const string Certificate = "certificate";

    public static IReadOnlyList<string> All { get; } = [Text, ClientSecret, ConnectionString, ServiceBus, Certificate];
}

// ---- Installer catalog (ConfigVault:Catalog in the vault's appsettings) ----

public sealed class VaultServiceDefinition
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";
}

public sealed class VaultServiceGrant
{
    public string Service { get; set; } = "";

    public string ConfigurationKey { get; set; } = "";
}

public sealed class VaultSecretDefinition
{
    public string Name { get; set; } = "";

    public string Description { get; set; } = "";

    public string Kind { get; set; } = VaultSecretKinds.Text;

    /// <summary>
    /// Certificates only: <c>signing</c> or <c>encryption</c> makes the vault generate a self-signed certificate while the
    /// secret has no value, so nobody has to handle its private key.
    /// </summary>
    public string? CertificateUsage { get; set; }

    /// <summary>Default assignments applied when the secret is first provisioned.</summary>
    public List<VaultServiceGrant> Grants { get; set; } = [];
}

// ---- Management API ----

public sealed record VaultManagementView(
    Guid Revision,
    IReadOnlyList<VaultServiceDefinition> Services,
    IReadOnlyList<VaultManagedSecret> Secrets,
    IReadOnlyList<VaultCredentialResponse> Credentials);

/// <param name="VersionId">Current encrypted version; null while the secret has no value.</param>
public sealed record VaultManagedSecret(
    string Name,
    string Description,
    string Kind,
    Guid? VersionId,
    DateTime? UpdatedAt,
    string? UpdatedBy,
    DateTime? ExpiresAt,
    IReadOnlyList<VaultServiceGrant> Grants);

public sealed record VaultCredentialResponse(
    Guid Id,
    string Service,
    DateTime IssuedAt,
    string IssuedBy,
    DateTime ExpiresAt,
    DateTime? RevokedAt,
    DateTime? LastUsedAt);

/// <summary>Writes a new value. Values are write-only: the API never returns them.</summary>
public sealed class SetVaultSecretValueRequest
{
    public Guid Revision { get; init; }

    [Required, StringLength(16384, MinimumLength = 1)]
    public string Value { get; init; } = "";
}

/// <summary>Replaces the complete set of services that receive a secret.</summary>
public sealed class SetVaultSecretAccessRequest
{
    public Guid Revision { get; init; }

    [Required, MaxLength(100)]
    public List<VaultServiceGrant> Grants { get; init; } = [];
}

public sealed class IssueServiceTokenRequest
{
    public DateTimeOffset ExpiresAt { get; init; }
}

/// <summary>The only time the token is visible. Store it in the service's protected settings.</summary>
public sealed record VaultCredentialIssuedResponse(Guid Id, string Service, string Token, DateTime ExpiresAt);

// ---- Service bootstrap ----

public sealed class VaultBootstrapResponse
{
    public Dictionary<string, string> Values { get; init; } = [];
}
