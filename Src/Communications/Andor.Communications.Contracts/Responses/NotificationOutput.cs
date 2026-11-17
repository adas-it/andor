using Andor.Foundation.Contracts.Results;

namespace Andor.Communications.Contracts.Responses;

public record NotificationOutput(
    Guid Id,
    Guid TypeId,
    string Type,
    Guid? RecipientId,
    string? RecipientEmail,
    string ContentLanguage,
    string Status,
    string? Trigger,
    string IdempotencyKey,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<NotificationDeliveryOutput> Deliveries);

public record NotificationDeliveryOutput(
    Guid Id,
    string Channel,
    string Status,
    string? Variant,
    Guid? TemplateId,
    int Attempts,
    string? LastError,
    DateTime? SentAt,
    DateTime? UpdatedAt);

public record NotificationAcceptedOutput(
    Guid NotificationId,
    string Status,
    bool Duplicate,
    IReadOnlyList<NotificationDeliveryOutput> Deliveries);

public record NotificationListOutput : PaginatedListOutput<NotificationOutput>
{
    public NotificationListOutput()
    {
    }

    public NotificationListOutput(int page, int perPage, int total, IReadOnlyList<NotificationOutput> items)
        : base(page, perPage, total, items)
    {
    }
}
