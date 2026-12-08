using Andor.Identity.Domain;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Andor.Identity.Application;

public sealed record MfaEnrollment(string Secret, string ProvisioningUri);

/// <summary>
/// RFC 6238 TOTP (SHA-1, 6 digits, 30 second step, one step of clock drift) with single-use recovery codes.
/// Mutates the given <see cref="ApplicationUser"/>; callers persist the change.
/// </summary>
public sealed class TotpMfaService(IDataProtectionProvider dataProtectionProvider, TimeProvider timeProvider)
{
    private const string DefaultIssuer = "Andor";
    private const string ProtectionPurpose = "Andor.Users.Totp.v1";
    private const int StepSeconds = 30;
    private const int RecoveryCodeCount = 10;
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(ProtectionPurpose);

    /// <summary>Starts (or resumes) an enrollment; null when the user already has MFA.</summary>
    public MfaEnrollment? BeginEnrollment(ApplicationUser user, string issuer = DefaultIssuer)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.MfaEnabled)
            return null;

        user.MfaPendingSecret ??= _protector.Protect(EncodeBase32(RandomNumberGenerator.GetBytes(20)));
        return CreateEnrollment(user, issuer);
    }

    public MfaEnrollment? GetPendingEnrollment(ApplicationUser user)
        => user.MfaEnabled || user.MfaPendingSecret is null ? null : CreateEnrollment(user, DefaultIssuer);

    /// <summary>Confirms the pending secret with a current code and returns the plain recovery codes, or null.</summary>
    public IReadOnlyList<string>? CompleteEnrollment(ApplicationUser user, string? code)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.MfaEnabled || user.MfaPendingSecret is null)
            return null;

        var step = FindMatchingStep(_protector.Unprotect(user.MfaPendingSecret), code, CurrentStep());
        if (step is null)
            return null;

        var recoveryCodes = Enumerable.Range(0, RecoveryCodeCount)
            .Select(_ => EncodeBase32(RandomNumberGenerator.GetBytes(16)))
            .ToArray();

        user.MfaSecret = user.MfaPendingSecret;
        user.MfaPendingSecret = null;
        user.MfaLastAcceptedStep = step;
        user.MfaRecoveryCodesJson = JsonSerializer.Serialize(recoveryCodes.Select(HashRecoveryCode).ToArray());
        user.MfaEnabledAt = timeProvider.GetUtcNow().UtcDateTime;
        return recoveryCodes;
    }

    /// <summary>Accepts a current TOTP code (each step only once) or consumes an unused recovery code.</summary>
    public bool Verify(ApplicationUser user, string? code)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.MfaSecret is null)
            return false;

        var step = FindMatchingStep(_protector.Unprotect(user.MfaSecret), code, CurrentStep());
        if (step is not null)
        {
            if (user.MfaLastAcceptedStep is { } last && step <= last)
                return false;

            user.MfaLastAcceptedStep = step;
            return true;
        }

        var normalized = NormalizeRecoveryCode(code);
        if (normalized is null || user.MfaRecoveryCodesJson is null)
            return false;

        var hashes = JsonSerializer.Deserialize<List<string>>(user.MfaRecoveryCodesJson) ?? [];
        var hash = HashRecoveryCode(normalized);
        var index = hashes.FindIndex(candidate => CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(candidate), Encoding.ASCII.GetBytes(hash)));
        if (index < 0)
            return false;

        hashes.RemoveAt(index);
        user.MfaRecoveryCodesJson = JsonSerializer.Serialize(hashes);
        return true;
    }

    public static void Reset(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.MfaSecret = null;
        user.MfaPendingSecret = null;
        user.MfaLastAcceptedStep = null;
        user.MfaRecoveryCodesJson = null;
        user.MfaEnabledAt = null;
    }

    /// <summary>Computes the code for a Base32 secret at a Unix time; exposed for tests and tooling.</summary>
    public static string ComputeCode(string base32Secret, DateTimeOffset at)
        => CreateCode(DecodeBase32(base32Secret), at.ToUnixTimeSeconds() / StepSeconds);

    private MfaEnrollment CreateEnrollment(ApplicationUser user, string issuerName)
    {
        var secret = _protector.Unprotect(user.MfaPendingSecret!);
        var label = Uri.EscapeDataString($"{issuerName}:{user.UserName}");
        var issuer = Uri.EscapeDataString(issuerName);
        return new MfaEnrollment(
            secret,
            $"otpauth://totp/{label}?secret={secret}&issuer={issuer}&algorithm=SHA1&digits=6&period={StepSeconds}");
    }

    private long CurrentStep() => timeProvider.GetUtcNow().ToUnixTimeSeconds() / StepSeconds;

    private static long? FindMatchingStep(string secret, string? code, long currentStep)
    {
        code = code?.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit))
            return null;

        var key = DecodeBase32(secret);
        for (var step = currentStep - 1; step <= currentStep + 1; step++)
        {
            if (CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(CreateCode(key, step)), Encoding.ASCII.GetBytes(code)))
                return step;
        }

        return null;
    }

    private static string CreateCode(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
#pragma warning disable CA5350 // RFC 6238 interoperability requires SHA-1 for standard authenticator apps.
        var hash = HMACSHA1.HashData(key, counter); // NOSONAR S4790: the algorithm RFC 6238 and authenticator apps use
#pragma warning restore CA5350
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24)
            | (hash[offset + 1] << 16)
            | (hash[offset + 2] << 8)
            | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string EncodeBase32(ReadOnlySpan<byte> data)
    {
        var result = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bitsLeft = 0;
        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                result.Append(Base32Alphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }

        if (bitsLeft > 0)
            result.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 31]);
        return result.ToString();
    }

    private static byte[] DecodeBase32(string value)
    {
        var output = new List<byte>(value.Length * 5 / 8);
        int buffer = 0, bitsLeft = 0;
        foreach (var character in value)
        {
            var digit = Base32Alphabet.IndexOf(char.ToUpperInvariant(character), StringComparison.Ordinal);
            if (digit < 0)
                throw new FormatException("The TOTP secret is not valid Base32.");
            buffer = (buffer << 5) | digit;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                output.Add((byte)(buffer >> (bitsLeft - 8)));
                bitsLeft -= 8;
            }
        }

        return [.. output];
    }

    private static string HashRecoveryCode(string code)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeRecoveryCode(code)!)));

    private static string? NormalizeRecoveryCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        var normalized = new string(code.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        return normalized.Length == 26 ? normalized : null;
    }
}
