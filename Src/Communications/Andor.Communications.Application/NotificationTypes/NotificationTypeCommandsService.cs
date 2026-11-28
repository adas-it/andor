using Akka.Actor;
using Akka.Hosting;
using Andor.Authorizations.Domain;
using Andor.Communications.Application.Actors;
using Andor.Communications.Application.Commands;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Application.NotificationTypes;

/// <summary>Write façade for notification types; every change goes through the per-type actor.</summary>
public class NotificationTypeCommandsService(ActorRegistry registry, TimeProvider timeProvider)
    : INotificationTypeCommandsService
{
    private readonly IActorRef _manager = registry.Get<NotificationTypeManagerActor>();

    public Task<ApplicationResult<NotificationTypeOutput?>> CreateAsync(
        CreateNotificationTypeInput input, ApplicationUser user, CancellationToken cancellationToken)
        => CreateAsync(input, [], false, user, cancellationToken);

    public async Task<ApplicationResult<NotificationTypeOutput?>> CreateAsync(
        CreateNotificationTypeInput input,
        IReadOnlyList<NotificationTemplateDraft> templates,
        bool force,
        ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationTypeOutput?>.Success();
        if (!TryParse(input.Category, input.Channels, response, out var category, out var channels))
        {
            return response;
        }

        return await AskAsync(new CreateNotificationTypeCommand(NotificationTypeId.New(), input.Key, input.Name,
            category, channels, templates, force, user, cancellationToken), response);
    }

    public async Task<ApplicationResult<NotificationTypeOutput?>> UpdateAsync(
        Guid id, UpdateNotificationTypeInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationTypeOutput?>.Success();
        if (!TryParse(input.Category, input.Channels, response, out var category, out var channels))
        {
            return response;
        }

        return await AskAsync(new UpdateNotificationTypeCommand(id, input.Name, category, channels, user,
            cancellationToken), response);
    }

    public async Task<ApplicationResult<NotificationTypeOutput?>> AddTemplateAsync(
        Guid id, NotificationTemplateInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationTypeOutput?>.Success();
        var channel = NotificationChannel.FromName(input.Channel);
        if (channel is null || channel == NotificationChannel.Undefined)
        {
            return response.AddError(NotificationErrors.InvalidChannel());
        }

        var draft = new NotificationTemplateDraft(channel, input.Variant, input.ContentLanguage,
            input.Subject ?? string.Empty, input.Body, input.IsDefault);
        return await AskAsync(new AddNotificationTemplateCommand(id, draft, user, cancellationToken), response);
    }

    public Task<ApplicationResult<NotificationTypeOutput?>> UpdateTemplateAsync(
        Guid id, Guid templateId, UpdateNotificationTemplateInput input, ApplicationUser user,
        CancellationToken cancellationToken)
        => AskAsync(new UpdateNotificationTemplateCommand(id, templateId, input.Subject ?? string.Empty, input.Body,
            input.IsDefault, user, cancellationToken), ApplicationResult<NotificationTypeOutput?>.Success());

    public Task<ApplicationResult<NotificationTypeOutput?>> RemoveTemplateAsync(
        Guid id, Guid templateId, ApplicationUser user, CancellationToken cancellationToken)
        => AskAsync(new RemoveNotificationTemplateCommand(id, templateId, user, cancellationToken),
            ApplicationResult<NotificationTypeOutput?>.Success());

    public async Task<ApplicationResult<NotificationTypeOutput?>> AddSelectionRuleAsync(
        Guid id, TemplateSelectionRuleInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationTypeOutput?>.Success();
        if (!TryParseRule(input, response, out var draft))
        {
            return response;
        }

        return await AskAsync(new AddSelectionRuleCommand(id, draft, user, cancellationToken), response);
    }

    public async Task<ApplicationResult<NotificationTypeOutput?>> UpdateSelectionRuleAsync(
        Guid id, Guid ruleId, TemplateSelectionRuleInput input, ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationTypeOutput?>.Success();
        if (!TryParseRule(input, response, out var draft))
        {
            return response;
        }

        return await AskAsync(new UpdateSelectionRuleCommand(id, ruleId, draft, user, cancellationToken), response);
    }

    public Task<ApplicationResult<NotificationTypeOutput?>> RemoveSelectionRuleAsync(
        Guid id, Guid ruleId, ApplicationUser user, CancellationToken cancellationToken)
        => AskAsync(new RemoveSelectionRuleCommand(id, ruleId, user, cancellationToken),
            ApplicationResult<NotificationTypeOutput?>.Success());

    public Task<ApplicationResult<NotificationTypeEditorOutput?>> SaveDraftAsync(
        Guid id, SaveDraftInput input, string? changedBy, ApplicationUser user, CancellationToken cancellationToken)
    {
        var draft = new TemplateDraft(input.Name,
            (input.Entries ?? []).Select(e => new TemplateDraftEntry(e.Channel, e.Language, e.Variant,
                e.Subject, e.PreviewText, e.Body, e.Enabled)).ToList());
        return AskEditorAsync(new SaveNotificationTypeDraftCommand(id, draft, changedBy, user, cancellationToken));
    }

    public Task<ApplicationResult<NotificationTypeEditorOutput?>> DiscardDraftAsync(
        Guid id, string? changedBy, ApplicationUser user, CancellationToken cancellationToken)
        => AskEditorAsync(new DiscardNotificationTypeDraftCommand(id, changedBy, user, cancellationToken));

    public Task<ApplicationResult<NotificationTypeEditorOutput?>> PublishAsync(
        Guid id, string? changedBy, ApplicationUser user, CancellationToken cancellationToken)
        => AskEditorAsync(new PublishNotificationTypeCommand(id, changedBy, user, cancellationToken));

    private async Task<ApplicationResult<NotificationTypeEditorOutput?>> AskEditorAsync(INotificationTypeCommand command)
    {
        var response = ApplicationResult<NotificationTypeEditorOutput?>.Success();
        var (result, type) = await _manager.Ask<(DomainResult, NotificationType?)>(command,
            TimeSpan.FromSeconds(30), command.CancellationToken);

        if (result.IsFailure)
        {
            await HandleNotificationResult.Handle(result, response);
            return response;
        }

        if (type is not null)
        {
            response.SetData(type.ToEditorOutput());
        }

        return response;
    }

    private async Task<ApplicationResult<NotificationTypeOutput?>> AskAsync(
        INotificationTypeCommand command, ApplicationResult<NotificationTypeOutput?> response)
    {
        var (result, type) = await _manager.Ask<(DomainResult, NotificationType?)>(command,
            TimeSpan.FromSeconds(30), command.CancellationToken);

        if (result.IsFailure)
        {
            await HandleNotificationResult.Handle(result, response);
            return response;
        }

        if (type is not null)
        {
            response.SetData(type.ToOutput(timeProvider.GetUtcNow().UtcDateTime));
        }

        return response;
    }

    private static bool TryParse(
        int categoryKey,
        IEnumerable<string>? channelNames,
        ApplicationResult<NotificationTypeOutput?> response,
        out NotificationCategory category,
        out IReadOnlyList<NotificationChannel> channels)
    {
        category = NotificationCategory.FromKey(categoryKey) ?? NotificationCategory.Undefined;
        var parsed = new List<NotificationChannel>();
        foreach (var name in channelNames ?? [])
        {
            var channel = NotificationChannel.FromName(name);
            if (channel is null || channel == NotificationChannel.Undefined)
            {
                response.AddError(NotificationErrors.InvalidChannel().ChangeInnerMessage($"Unknown channel '{name}'."));
                channels = parsed;
                return false;
            }

            parsed.Add(channel);
        }

        channels = parsed;
        return true;
    }

    private static bool TryParseRule(
        TemplateSelectionRuleInput input,
        ApplicationResult<NotificationTypeOutput?> response,
        out SelectionRuleDraft draft)
    {
        NotificationChannel? channel = null;
        if (!string.IsNullOrWhiteSpace(input.Channel))
        {
            channel = NotificationChannel.FromName(input.Channel);
            if (channel is null || channel == NotificationChannel.Undefined)
            {
                response.AddError(NotificationErrors.InvalidChannel());
                draft = default!;
                return false;
            }
        }

        draft = new SelectionRuleDraft(input.Name, input.Variant, channel, input.StartMonth, input.StartDay,
            input.EndMonth, input.EndDay, input.Priority, input.Enabled);
        return true;
    }
}
