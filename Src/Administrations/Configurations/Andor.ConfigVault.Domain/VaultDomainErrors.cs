using Andor.Domain.Common.ValuesObjects;

namespace Andor.ConfigVault.Domain;

public static class VaultDomainErrors
{
    public static readonly DomainErrorCode InvalidName = DomainErrorCode.New(11_101);
    public static readonly DomainErrorCode InvalidAssignment = DomainErrorCode.New(11_102);
    public static readonly DomainErrorCode InvalidExpiry = DomainErrorCode.New(11_103);
    public static readonly DomainErrorCode AlreadyRevoked = DomainErrorCode.New(11_104);
}

/// <summary>Shared naming rules for secret names, service ids and configuration keys.</summary>
public static class VaultNames
{
    public const int MaxNameLength = 128;
    public const int MaxKeyLength = 256;
    public const int MaxValueLength = 16384;
    public const int MaxAssignmentsPerService = 100;

    /// <summary>1-128 lowercase ASCII letters, digits, dots, underscores or hyphens; starts with a letter or digit.</summary>
    public static bool IsValidName(string? name) => name is { Length: > 0 and <= MaxNameLength }
        && char.IsAsciiLetterOrDigit(name[0])
        && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');

    /// <summary>
    /// Colon-separated configuration key (for example <c>ConnectionStrings:Communication</c>). The environment
    /// convention <c>__</c> and the vault's own <c>ConfigVault</c> section are rejected.
    /// </summary>
    public static bool IsValidKey(string? key) => !string.IsNullOrWhiteSpace(key) && key.Length <= MaxKeyLength
        && !key.Contains("__", StringComparison.Ordinal)
        && key.Split(':').All(p => p.Length > 0 && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
        && !key.Equals("ConfigVault", StringComparison.OrdinalIgnoreCase)
        && !key.StartsWith("ConfigVault:", StringComparison.OrdinalIgnoreCase);
}
