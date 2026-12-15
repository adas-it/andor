namespace Andor.Onboarding.Infrastructure;

/// <summary>
/// The "request-notification" queue payload as Onboarding sends it. Owned by this module: only the JSON shape is
/// shared with Communications (ADR-0006), never its Contracts project.
/// </summary>
public sealed record RequestNotificationInput(
    string? Type = null,
    Guid? UserId = null,
    string? RecipientEmail = null,
    string? ContentLanguage = null,
    Dictionary<string, string>? Values = null,
    string? Trigger = null);
