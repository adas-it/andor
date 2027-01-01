namespace Andor.Communications.Application.Channels;

/// <summary>
/// The key pair (VAPID, RFC 8292) that identifies Lemven to the push services of the browsers. The API needs only the
/// public key, which the web app uses to subscribe; the Function that delivers needs both. Changing the pair
/// invalidates every device already registered.
/// </summary>
public sealed class WebPushOptions
{
    public const string Section = "WebPush";

    public string PublicKey { get; set; } = string.Empty;

    /// <summary>Secret.</summary>
    public string PrivateKey { get; set; } = string.Empty;

    /// <summary>Contact for the push services: a <c>mailto:</c> or <c>https:</c> address. Empty uses the app's address.</summary>
    public string Subject { get; set; } = string.Empty;
}
