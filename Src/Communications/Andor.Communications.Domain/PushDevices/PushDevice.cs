using System.Security.Cryptography;
using System.Text;
using Andor.Domain.Common.ValuesObjects;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.PushDevices;

/// <summary>
/// A browser (or installed web app) where a person turned notices on: the address its push service gave and the keys
/// that encrypt what is sent to it. It belongs to one person at a time, the last one who turned notices on there.
/// </summary>
public class PushDevice : Entity<PushDeviceId>
{
    public const int EndpointMaxLength = 2000;
    public const int KeyMaxLength = 200;

    /// <summary>
    /// The push services of the browsers. The server posts to this address, so any other host is refused: it would let
    /// a user make the server call an address of their choice.
    /// </summary>
    private static readonly string[] Hosts = ["fcm.googleapis.com", "updates.push.services.mozilla.com"];
    private static readonly string[] HostSuffixes = [".push.apple.com", ".notify.windows.com", ".push.services.mozilla.com"];

    public RecipientId RecipientId { get; private set; }
    public string Endpoint { get; private set; } = string.Empty;

    /// <summary>SHA-256 of the endpoint, which is too long for a unique index.</summary>
    public string EndpointHash { get; private set; } = string.Empty;
    public string P256dh { get; private set; } = string.Empty;
    public string Auth { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }

    private PushDevice()
    {
    }

    public static (DomainResult, PushDevice?) New(RecipientId recipientId, string? endpoint, string? p256dh, string? auth, DateTime now)
    {
        var device = new PushDevice
        {
            Id = PushDeviceId.New(),
            Endpoint = endpoint?.Trim() ?? string.Empty,
            CreatedAt = now,
        };
        device.EndpointHash = HashOf(device.Endpoint);
        device.Assign(recipientId, p256dh, auth);

        var result = device.Validate();
        return result.IsFailure ? (result, null) : (result, device);
    }

    /// <summary>Notices were turned on again there, by the same person or by another who now uses the device.</summary>
    public DomainResult Reassign(RecipientId recipientId, string? p256dh, string? auth)
    {
        Assign(recipientId, p256dh, auth);
        return Validate();
    }

    public static string HashOf(string endpoint)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));

    private void Assign(RecipientId recipientId, string? p256dh, string? auth)
    {
        RecipientId = recipientId;
        P256dh = p256dh?.Trim() ?? string.Empty;
        Auth = auth?.Trim() ?? string.Empty;
    }

    protected override DomainResult Validate()
    {
        if (Endpoint.Length > EndpointMaxLength || !IsPushService(Endpoint))
        {
            AddNotification(nameof(Endpoint), "The address is not one of a known push service.", CommonErrorCodes.Validation);
        }

        // Uncompressed P-256 point and 16-byte secret (RFC 8291).
        if (!HasBytes(P256dh, 65) || !HasBytes(Auth, 16))
        {
            AddNotification(nameof(P256dh), "The keys of the device are not valid.", CommonErrorCodes.Validation);
        }

        return base.Validate();
    }

    private static bool IsPushService(string endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && (Hosts.Contains(uri.Host) || HostSuffixes.Any(suffix => uri.Host.EndsWith(suffix, StringComparison.Ordinal)));

    private static bool HasBytes(string base64Url, int length)
    {
        if (base64Url.Length > KeyMaxLength)
        {
            return false;
        }

        try
        {
            return System.Buffers.Text.Base64Url.DecodeFromChars(base64Url).Length == length;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
