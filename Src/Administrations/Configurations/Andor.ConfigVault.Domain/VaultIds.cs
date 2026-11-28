using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.ConfigVault.Domain;

public readonly record struct VaultSecretId : IId<VaultSecretId>
{
    private VaultSecretId(Guid value) => Value = value;

    public Guid Value { get; init; }

    public static VaultSecretId Empty => new(Guid.Empty);

    public static VaultSecretId New() => new(Guid.CreateVersion7());

    public static VaultSecretId Load(Guid value) => new(value);

    public override string ToString() => Value.ToString("N");

    public static implicit operator Guid(VaultSecretId id) => id.Value;
}

public readonly record struct VaultCredentialId : IId<VaultCredentialId>
{
    private VaultCredentialId(Guid value) => Value = value;

    public Guid Value { get; init; }

    public static VaultCredentialId Empty => new(Guid.Empty);

    public static VaultCredentialId New() => new(Guid.CreateVersion7());

    public static VaultCredentialId Load(Guid value) => new(value);

    public override string ToString() => Value.ToString("N");

    public static implicit operator Guid(VaultCredentialId id) => id.Value;
}
