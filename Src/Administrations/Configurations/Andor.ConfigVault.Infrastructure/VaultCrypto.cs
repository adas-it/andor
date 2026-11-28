using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Domain;
using Microsoft.AspNetCore.DataProtection;

namespace Andor.ConfigVault.Infrastructure;

/// <summary>
/// ASP.NET Data Protection; the key ring is protected by the vault's RSA certificate. The purpose chain binds every
/// ciphertext to its secret id and version id, so ciphertexts cannot be swapped between secrets or versions.
/// </summary>
internal sealed class VaultSecretProtector(IDataProtectionProvider provider) : IVaultSecretProtector
{
    private const string Purpose = "Andor.ConfigVault.Secret.v1";

    public string Protect(VaultSecretId secretId, Guid versionId, string value)
        => Protector(secretId, versionId).Protect(value);

    public string Unprotect(VaultSecretId secretId, Guid versionId, string protectedValue)
        => Protector(secretId, versionId).Unprotect(protectedValue);

    private IDataProtector Protector(VaultSecretId secretId, Guid versionId)
        => provider.CreateProtector(Purpose, secretId.Value.ToString("N"), versionId.ToString("N"));
}

/// <summary>
/// Reader tokens <c>cv1.&lt;credential id&gt;.&lt;43 base64url chars&gt;</c>: 32 random bytes, only their SHA-256
/// hash is stored, compared in constant time.
/// </summary>
internal sealed class VaultTokenCodec : IVaultTokenCodec
{
    private const string Prefix = "cv1.";
    private const int TokenLength = 80;

    private static readonly SearchValues<char> TokenCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    public IssuedVaultToken Issue(VaultCredentialId credentialId)
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        try
        {
            return new IssuedVaultToken($"{Prefix}{credentialId.Value:N}.{Base64Url.EncodeToString(secret)}", SHA256.HashData(secret));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    public bool TryReadId(string token, out VaultCredentialId credentialId)
    {
        credentialId = default;
        if (token is not { Length: TokenLength } || !token.StartsWith(Prefix, StringComparison.Ordinal) || token[36] != '.'
            || token.AsSpan(37).IndexOfAnyExcept(TokenCharacters) >= 0
            || !Guid.TryParseExact(token.AsSpan(4, 32), "N", out var id))
            return false;

        credentialId = VaultCredentialId.Load(id);
        return true;
    }

    public bool Verify(string token, VaultCredentialId credentialId, byte[] expectedHash)
    {
        ArgumentNullException.ThrowIfNull(expectedHash);

        if (!TryReadId(token, out var id) || id != credentialId || expectedHash.Length != 32)
            return false;

        byte[] secret;
        try
        {
            secret = Base64Url.DecodeFromChars(token.AsSpan(37));
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            return secret.Length == 32 && CryptographicOperations.FixedTimeEquals(SHA256.HashData(secret), expectedHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }
}
