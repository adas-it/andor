using Andor.Authorizations.Domain;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Application.Commands;

namespace Andor.Communications.Application.Commands;

public interface INotificationTypeCommand : ICommands<NotificationTypeId>
{
}

public record NotificationTemplateDraft(
    NotificationChannel Channel,
    string Variant,
    string ContentLanguage,
    string Subject,
    string Body,
    bool IsDefault);

public record CreateNotificationTypeCommand(
    NotificationTypeId Id,
    string Key,
    string Name,
    NotificationCategory Category,
    IReadOnlyList<NotificationChannel> Channels,
    IReadOnlyList<NotificationTemplateDraft> Templates,
    bool Force,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record UpdateNotificationTypeCommand(
    NotificationTypeId Id,
    string Name,
    NotificationCategory Category,
    IReadOnlyList<NotificationChannel> Channels,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record AddNotificationTemplateCommand(
    NotificationTypeId Id,
    NotificationTemplateDraft Template,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record UpdateNotificationTemplateCommand(
    NotificationTypeId Id,
    NotificationTemplateId TemplateId,
    string Subject,
    string Body,
    bool IsDefault,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record RemoveNotificationTemplateCommand(
    NotificationTypeId Id,
    NotificationTemplateId TemplateId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record SelectionRuleDraft(
    string Name,
    string Variant,
    NotificationChannel? Channel,
    int StartMonth,
    int StartDay,
    int EndMonth,
    int EndDay,
    int Priority,
    bool Enabled);

public record AddSelectionRuleCommand(
    NotificationTypeId Id,
    SelectionRuleDraft Rule,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record UpdateSelectionRuleCommand(
    NotificationTypeId Id,
    TemplateSelectionRuleId RuleId,
    SelectionRuleDraft Rule,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record RemoveSelectionRuleCommand(
    NotificationTypeId Id,
    TemplateSelectionRuleId RuleId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record SaveNotificationTypeDraftCommand(
    NotificationTypeId Id,
    TemplateDraft Draft,
    string? ChangedBy,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record DiscardNotificationTypeDraftCommand(
    NotificationTypeId Id,
    string? ChangedBy,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;

public record PublishNotificationTypeCommand(
    NotificationTypeId Id,
    string? ChangedBy,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : INotificationTypeCommand;
