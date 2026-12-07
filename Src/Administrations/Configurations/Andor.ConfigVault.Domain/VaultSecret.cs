using Andor.ConfigVault.Domain.Events;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.ConfigVault.Domain;

/// <summary>
/// A named secret. Its values are immutable, encrypted <see cref="VaultSecretVersion"/> rows; the aggregate only
/// points at the current one. <see cref="Assignments"/> decide which service receives it under which key.
/// </summary>
public sealed class VaultSecret : AggregateRoot<VaultSecretId>
{
    private readonly List<VaultAssignment> _assignments = [];

    private VaultSecret()
    {
    }

    private VaultSecret(VaultSecretId id, string name, DateTime now, string actor)
    {
        Id = id;
        Name = name;
        UpdatedAt = now;
        UpdatedBy = actor;
    }

    public string Name { get; private set; } = "";

    /// <summary>Concurrency token: changes on every new value.</summary>
    public Guid CurrentVersionId { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public string UpdatedBy { get; private set; } = "";

    /// <summary>When the current value stops working; null for values without a known expiry.</summary>
    public DateTime? ExpiresAt { get; private set; }

    public IReadOnlyCollection<VaultAssignment> Assignments => _assignments;

    /// <summary>Creates a secret without a value; assignments start from the installer catalog defaults.</summary>
    public static (DomainResult Result, VaultSecret? Secret) Create(string name,
        IReadOnlyCollection<(string Service, string ConfigurationKey)> defaultAssignments, VaultActor actor, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!VaultNames.IsValidName(name))
        {
            return (DomainResult.Failure([new Notification(nameof(Name), "Invalid secret name.", VaultDomainErrors.InvalidName)]), null);
        }

        var secret = new VaultSecret(VaultSecretId.New(), name, now, actor.Name);
        var assigned = secret.ReplaceAssignments(defaultAssignments);
        return assigned.IsSuccess ? (assigned, secret) : (assigned, null);
    }

    /// <summary>
    /// Points the secret at a new encrypted version. The caller reserves <paramref name="versionId"/> with
    /// <see cref="VaultSecretVersion.NewId"/> first, because the ciphertext is bound to secret id + version id.
    /// </summary>
    public VaultSecretVersion SetValue(Guid versionId, string protectedValue, VaultActor actor, DateTime now,
        DateTime? expiresAt = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(protectedValue);
        ArgumentNullException.ThrowIfNull(actor);

        var version = VaultSecretVersion.Create(Id, versionId, protectedValue, actor.Name, now);
        CurrentVersionId = version.Id;
        ExpiresAt = expiresAt;
        Touch(actor, now);
        RaiseDomainEvent(VaultAuditEvent.Create(actor, "secret.value.set", Name, Id.Value, now));
        return version;
    }

    /// <summary>Replaces who receives this secret. Each service at most once, each key valid.</summary>
    public DomainResult SetAssignments(IReadOnlyCollection<(string Service, string ConfigurationKey)> assignments,
        VaultActor actor, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var result = ReplaceAssignments(assignments);
        if (result.IsFailure)
        {
            return result;
        }

        Touch(actor, now);
        RaiseDomainEvent(VaultAuditEvent.Create(actor, "secret.access.set", Name, Id.Value, now));
        return result;
    }

    private DomainResult ReplaceAssignments(IReadOnlyCollection<(string Service, string ConfigurationKey)> assignments)
    {
        ArgumentNullException.ThrowIfNull(assignments);

        if (assignments.Any(a => !VaultNames.IsValidName(a.Service) || !VaultNames.IsValidKey(a.ConfigurationKey))
            || assignments.Select(a => a.Service).Distinct(StringComparer.Ordinal).Count() != assignments.Count)
        {
            return DomainResult.Failure([new Notification(nameof(Assignments),
                "Each service may receive the secret once, under a valid colon-separated configuration key.",
                VaultDomainErrors.InvalidAssignment)]);
        }

        // Diff instead of clear + re-add: owned rows keep their identity (secret, service).
        _assignments.RemoveAll(existing => !assignments.Any(a => a.Service == existing.Service));
        foreach (var (service, key) in assignments)
        {
            var existing = _assignments.Find(a => a.Service == service);
            if (existing is null)
                _assignments.Add(new VaultAssignment(Name, service, key));
            else
                existing.ChangeKey(key);
        }

        return DomainResult.Success();
    }

    private void Touch(VaultActor actor, DateTime now)
    {
        UpdatedAt = now;
        UpdatedBy = actor.Name;
    }
}

/// <summary>Grants one service the secret under one configuration key.</summary>
public sealed class VaultAssignment
{
    private VaultAssignment()
    {
    }

    internal VaultAssignment(string secretName, string service, string configurationKey)
    {
        SecretName = secretName;
        Service = service;
        ConfigurationKey = configurationKey;
    }

    public string SecretName { get; private set; } = "";

    public string Service { get; private set; } = "";

    public string ConfigurationKey { get; private set; } = "";

    internal void ChangeKey(string configurationKey) => ConfigurationKey = configurationKey;
}

/// <summary>An immutable encrypted value. The ciphertext is bound to the secret id and this version id.</summary>
public sealed class VaultSecretVersion
{
    private VaultSecretVersion()
    {
    }

    public Guid Id { get; private set; }

    public VaultSecretId SecretId { get; private set; }

    public string ProtectedValue { get; private set; } = "";

    public DateTime CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = "";

    public static Guid NewId() => Guid.CreateVersion7();

    internal static VaultSecretVersion Create(VaultSecretId secretId, Guid id, string protectedValue, string createdBy, DateTime now)
        => new() { Id = id, SecretId = secretId, ProtectedValue = protectedValue, CreatedBy = createdBy, CreatedAt = now };
}
