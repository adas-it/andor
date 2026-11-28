using Andor.Authorizations.Domain;
using Andor.Communications.Application.Commands;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Foundation.Contracts.Results;

namespace Andor.Communications.Application.Interfaces;

public interface INotificationTypeCommandsService
{
    Task<ApplicationResult<NotificationTypeOutput?>> CreateAsync(
        CreateNotificationTypeInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> CreateAsync(
        CreateNotificationTypeInput input,
        IReadOnlyList<NotificationTemplateDraft> templates,
        bool force,
        ApplicationUser user,
        CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> UpdateAsync(
        Guid id, UpdateNotificationTypeInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> AddTemplateAsync(
        Guid id, NotificationTemplateInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> UpdateTemplateAsync(
        Guid id, Guid templateId, UpdateNotificationTemplateInput input, ApplicationUser user,
        CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> RemoveTemplateAsync(
        Guid id, Guid templateId, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> AddSelectionRuleAsync(
        Guid id, TemplateSelectionRuleInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> UpdateSelectionRuleAsync(
        Guid id, Guid ruleId, TemplateSelectionRuleInput input, ApplicationUser user,
        CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> RemoveSelectionRuleAsync(
        Guid id, Guid ruleId, ApplicationUser user, CancellationToken cancellationToken);

    /// <summary>Stores the editor's working copy without touching what is published.</summary>
    Task<ApplicationResult<NotificationTypeEditorOutput?>> SaveDraftAsync(
        Guid id, SaveDraftInput input, string? changedBy, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeEditorOutput?>> DiscardDraftAsync(
        Guid id, string? changedBy, ApplicationUser user, CancellationToken cancellationToken);

    /// <summary>Applies the draft to the live templates and bumps the published version.</summary>
    Task<ApplicationResult<NotificationTypeEditorOutput?>> PublishAsync(
        Guid id, string? changedBy, ApplicationUser user, CancellationToken cancellationToken);
}

/// <summary>Sends the editor's working copy to one address through the real channel senders.</summary>
public interface INotificationTestSendService
{
    Task<ApplicationResult<TestSendOutput?>> SendAsync(
        Guid typeId, TestSendInput input, string? changedBy, Guid requestedBy, CancellationToken cancellationToken);
}

public interface INotificationTypeQueriesService
{
    Task<ApplicationResult<IReadOnlyList<NotificationTypeSummaryOutput>?>> ListAsync(CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeOutput?>> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationTypeEditorOutput?>> GetEditorAsync(Guid id, CancellationToken cancellationToken);

    IReadOnlyList<NotificationChannelOutput> GetChannels();

    IReadOnlyList<NotificationChannelOutput> GetCategories();
}

/// <summary>Accepts one logical notification, resolves its channels and hands it over for delivery.</summary>
public interface INotificationRequestService
{
    Task<ApplicationResult<NotificationAcceptedOutput?>> RequestAsync(
        RequestNotificationInput input, Guid requestedBy, CancellationToken cancellationToken);

    /// <param name="dispatchInline">Overrides the configured dispatch mode when set.</param>
    Task<ApplicationResult<NotificationAcceptedOutput?>> RequestAsync(
        RequestNotificationInput input, Guid requestedBy, bool? dispatchInline, CancellationToken cancellationToken);
}

/// <summary>Delivers the pending or failed channel deliveries of a stored notification.</summary>
public interface INotificationDispatcher
{
    Task<ApplicationResult<NotificationOutput?>> DispatchAsync(Guid notificationId, CancellationToken cancellationToken);
}

public interface INotificationCommandsService
{
    /// <summary>Re-attempts only the failed channels of a notification; sent channels are never repeated.</summary>
    Task<ApplicationResult<NotificationOutput?>> RetryAsync(Guid notificationId, Guid requestedBy,
        CancellationToken cancellationToken);
}

public interface INotificationQueriesService
{
    Task<ApplicationResult<NotificationListOutput?>> SearchAsync(NotificationSearchInput input,
        CancellationToken cancellationToken);

    Task<ApplicationResult<NotificationOutput?>> GetAsync(Guid id, CancellationToken cancellationToken);
}
