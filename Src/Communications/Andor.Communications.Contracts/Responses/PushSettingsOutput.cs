namespace Andor.Communications.Contracts.Responses;

/// <param name="PublicKey">The server's public key (base64url) for <c>pushManager.subscribe</c>; null when push is off.</param>
public sealed record PushSettingsOutput(string? PublicKey);
