using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Andor.Foundation.Infrastructure.Encryption;

/// <summary>
/// Encrypts the sensitive text columns (names, descriptions, chat, history) so a SELECT or a stolen backup shows nothing.
/// AES-256-GCM, one key per column derived (HKDF) from the data key, a random nonce per value and the column as associated
/// data, so a value cannot be moved to another column. A value is <c>enc:v1:</c> + base64(nonce | tag | ciphertext); the
/// version lets the key or the algorithm be replaced later (read both, re-encrypt in the background).
/// Without a data key everything passes through as plain text, so a deploy never breaks before the secret exists; a stored
/// encrypted value without a key fails loudly instead of showing gibberish. Plain text already stored is read as it is and
/// encrypted by <see cref="EncryptionBackfill"/>.
/// </summary>
public static class FieldEncryption
{
    public const string Prefix = "enc:v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static byte[]? _dataKey;

    /// <summary>True when a data key is configured and new values are encrypted.</summary>
    public static bool Enabled => _dataKey is not null;

    /// <summary>Sets the key from <c>Encryption:DataKey</c> (base64, 32 bytes). Null or empty disables encryption.</summary>
    public static void Configure(string? base64Key)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            _dataKey = null;
            return;
        }

        var key = Convert.FromBase64String(base64Key.Trim());
        if (key.Length != 32)
        {
            throw new InvalidOperationException("Encryption:DataKey must be 32 bytes (base64).");
        }

        _dataKey = key;
    }

    public static bool IsEncrypted(string? value) => value is not null && value.StartsWith(Prefix, StringComparison.Ordinal);

    private static byte[] ColumnKey(byte[] dataKey, string purpose)
        => HKDF.DeriveKey(HashAlgorithmName.SHA256, dataKey, 32, salt: null, info: Encoding.UTF8.GetBytes("andor-field:" + purpose));

    /// <summary>Encrypts <paramref name="value"/> for <paramref name="purpose"/> ("Schema.Table.Column"); plain when no key is set.</summary>
    public static string? Protect(string? value, string purpose)
    {
        if (value is null || _dataKey is null || IsEncrypted(value))
        {
            return value;
        }

        var plain = Encoding.UTF8.GetBytes(value);
        var blob = new byte[NonceSize + TagSize + plain.Length];
        var nonce = blob.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(ColumnKey(_dataKey, purpose), TagSize);
        aes.Encrypt(nonce, plain, blob.AsSpan(NonceSize + TagSize), blob.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(purpose));
        return Prefix + Convert.ToBase64String(blob);
    }

    /// <summary>Decrypts a value of <paramref name="purpose"/>; plain text (not yet encrypted) is returned as it is.</summary>
    public static string? Unprotect(string? value, string purpose)
    {
        if (!IsEncrypted(value))
        {
            return value;
        }

        if (_dataKey is null)
        {
            throw new InvalidOperationException($"A value of {purpose} is encrypted but Encryption:DataKey is not configured.");
        }

        var blob = Convert.FromBase64String(value![Prefix.Length..]);
        var plain = new byte[blob.Length - NonceSize - TagSize];
        using var aes = new AesGcm(ColumnKey(_dataKey, purpose), TagSize);
        aes.Decrypt(blob.AsSpan(0, NonceSize), blob.AsSpan(NonceSize + TagSize), blob.AsSpan(NonceSize, TagSize), plain,
            Encoding.UTF8.GetBytes(purpose));
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>The converter of a text column: encrypts on write, decrypts on read.</summary>
    public static ValueConverter<string, string> Converter(string purpose)
        => new(v => Protect(v, purpose)!, v => Unprotect(v, purpose)!);

    /// <summary>The longest encrypted text a plain text of <paramref name="chars"/> characters can become.</summary>
    public static int EncryptedLength(int chars) => Prefix.Length + (((chars * 3) + NonceSize + TagSize + 2) / 3 * 4);
}
