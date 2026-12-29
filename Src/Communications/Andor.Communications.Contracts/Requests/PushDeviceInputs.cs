namespace Andor.Communications.Contracts.Requests;

/// <summary>What the browser's <c>PushSubscription.toJSON()</c> gives; the keys are base64url.</summary>
public sealed record PushDeviceInput(string? Endpoint, string? P256dh, string? Auth);

public sealed record PushDeviceRemovalInput(string? Endpoint);
