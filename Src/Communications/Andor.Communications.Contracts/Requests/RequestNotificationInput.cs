namespace Andor.Communications.Contracts.Requests;

/// <summary>
/// Request for one logical notification. Identify the notification type by <see cref="Type"/> (its key,
/// e.g. "welcome") or <see cref="TypeId"/>. Give either a <see cref="UserId"/> (recipient data, language
/// and consent come from the recipient projection) or an explicit <see cref="RecipientEmail"/> plus
/// <see cref="ContentLanguage"/> (optionally with an already resolved <see cref="RecipientId"/> for the
/// in-app and push channels, used as-is without enrichment). <see cref="Channels"/> narrows the type's enabled channels;
/// <see cref="Variant"/> forces a template variant; <see cref="IdempotencyKey"/> makes retries safe.
/// </summary>
public record RequestNotificationInput(
    string? Type = null,
    Guid? TypeId = null,
    Guid? UserId = null,
    string? RecipientEmail = null,
    string? ContentLanguage = null,
    Dictionary<string, string>? Values = null,
    List<string>? Channels = null,
    string? Variant = null,
    string? IdempotencyKey = null,
    string? Trigger = null,
    Guid? RecipientId = null);

public record NotificationSearchInput(
    string? Type = null,
    int? Status = null,
    string? Recipient = null,
    string? Trigger = null,
    int? SinceDays = null,
    int Page = 1,
    int PerPage = 20);
