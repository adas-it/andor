using Akka.Actor;
using Andor.Authorizations.Application;
using Andor.Communications.Application.Commands;
using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.Application.Actors;

/// <summary>
/// Serializes every write to one notification type. Each command loads a tracked copy of the
/// aggregate in a fresh DI scope, applies the change and persists it, so concurrent edits of the
/// same type are applied one after another. Replies with <c>(DomainResult, NotificationType?)</c>.
/// </summary>
public class NotificationTypeActor : ReceiveActor, IWithUnboundedStash
{
    private readonly NotificationTypeId _id;
    private readonly IServiceProvider _serviceProvider;

    public IStash? Stash { get; set; }

    public NotificationTypeActor(NotificationTypeId id, IServiceProvider serviceProvider)
    {
        _id = id;
        _serviceProvider = serviceProvider;

        Become(Loading);
    }

    protected override void PreStart()
    {
        Self.Tell(new PreLoad());
        base.PreStart();
    }

    private void Loading()
    {
        Receive<PreLoad>(_ =>
        {
            Become(Ready);
            Stash!.UnstashAll();
        });

        ReceiveAsync<CreateNotificationTypeCommand>(HandleCreateAsync);

        ReceiveAny(_ => Stash!.Stash());
    }

    private void Ready()
    {
        ReceiveAsync<CreateNotificationTypeCommand>(HandleCreateAsync);

        ReceiveAsync<UpdateNotificationTypeCommand>(cmd => MutateAsync(cmd,
            type => type.Update(cmd.Name, cmd.Category, cmd.Channels)));

        ReceiveAsync<AddNotificationTemplateCommand>(cmd => MutateAsync(cmd,
            type => type.AddTemplate(cmd.Template.Channel, cmd.Template.Variant, cmd.Template.ContentLanguage,
                cmd.Template.Subject, cmd.Template.Body, cmd.Template.IsDefault).Item1));

        ReceiveAsync<UpdateNotificationTemplateCommand>(cmd => MutateAsync(cmd,
            type => type.UpdateTemplate(cmd.TemplateId, cmd.Subject, cmd.Body, cmd.IsDefault)));

        ReceiveAsync<RemoveNotificationTemplateCommand>(cmd => MutateAsync(cmd,
            type => type.RemoveTemplate(cmd.TemplateId)));

        ReceiveAsync<AddSelectionRuleCommand>(cmd => MutateAsync(cmd,
            type => type.AddSelectionRule(cmd.Rule.Name, cmd.Rule.Variant, cmd.Rule.Channel, cmd.Rule.StartMonth,
                cmd.Rule.StartDay, cmd.Rule.EndMonth, cmd.Rule.EndDay, cmd.Rule.Priority, cmd.Rule.Enabled).Item1));

        ReceiveAsync<UpdateSelectionRuleCommand>(cmd => MutateAsync(cmd,
            type => type.UpdateSelectionRule(cmd.RuleId, cmd.Rule.Name, cmd.Rule.Variant, cmd.Rule.Channel,
                cmd.Rule.StartMonth, cmd.Rule.StartDay, cmd.Rule.EndMonth, cmd.Rule.EndDay, cmd.Rule.Priority,
                cmd.Rule.Enabled)));

        ReceiveAsync<RemoveSelectionRuleCommand>(cmd => MutateAsync(cmd,
            type => type.RemoveSelectionRule(cmd.RuleId)));

        ReceiveAsync<SaveNotificationTypeDraftCommand>(cmd => MutateAsync(cmd,
            type => type.SaveDraft(cmd.Draft, cmd.ChangedBy, DateTime.UtcNow)));

        ReceiveAsync<DiscardNotificationTypeDraftCommand>(cmd => MutateAsync(cmd,
            type => type.DiscardDraft(cmd.ChangedBy, DateTime.UtcNow)));

        ReceiveAsync<PublishNotificationTypeCommand>(cmd => MutateAsync(cmd,
            type => type.Publish(cmd.ChangedBy, DateTime.UtcNow)));
    }

    private async Task HandleCreateAsync(CreateNotificationTypeCommand cmd)
    {
        var sender = Sender;
        using var scope = _serviceProvider.CreateScope();
        var userContext = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();
        userContext.CurrentUser = cmd.CurrentUser;

        try
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsNotificationTypeRepository>();
            var validator = scope.ServiceProvider.GetRequiredService<INotificationTypeValidator>();

            if (await repo.GetByIdAsync(_id, cmd.CancellationToken) is not null
                || await repo.KeyExistsAsync(NotificationType.NormalizeKey(cmd.Key), cmd.CancellationToken))
            {
                sender.Tell((Failure(nameof(cmd.Key), $"Notification type '{cmd.Key}' already exists.",
                    CommunicationsErrorCodes.DuplicateKey), (NotificationType?)null));
                return;
            }

            var (result, type) = await NotificationType.NewAsync(_id, cmd.Key, cmd.Name, cmd.Category, cmd.Channels,
                cmd.Force, cmd.CurrentUser.UserId, validator, cmd.CancellationToken);

            if (result.IsFailure || type is null)
            {
                sender.Tell((result, (NotificationType?)null));
                return;
            }

            foreach (var draft in cmd.Templates)
            {
                var (templateResult, _) = type.AddTemplate(draft.Channel, draft.Variant, draft.ContentLanguage,
                    draft.Subject, draft.Body, draft.IsDefault);
                if (templateResult.IsFailure)
                {
                    sender.Tell((templateResult, (NotificationType?)null));
                    return;
                }
            }

            await repo.PersistAsync(type, cmd.CancellationToken);
            sender.Tell((result, (NotificationType?)type));
        }
        catch (Exception ex)
        {
            sender.Tell(new Status.Failure(ex));
        }
        finally
        {
            userContext.CurrentUser = null;
            BecomeReadyIfLoading();
        }
    }

    private async Task MutateAsync(INotificationTypeCommand cmd, Func<NotificationType, DomainResult> mutate)
    {
        var sender = Sender;
        using var scope = _serviceProvider.CreateScope();
        var userContext = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();
        userContext.CurrentUser = cmd.CurrentUser;

        try
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsNotificationTypeRepository>();
            var type = await repo.GetForUpdateAsync(_id, cmd.CancellationToken);

            if (type is null)
            {
                sender.Tell((Failure("id", $"Notification type '{_id}' not found.",
                    CommunicationsErrorCodes.NotificationTypeNotFound), (NotificationType?)null));
                return;
            }

            var result = mutate(type);
            if (result.IsSuccess)
            {
                await repo.PersistAsync(type, cmd.CancellationToken);
            }

            sender.Tell((result, result.IsSuccess ? type : null));
        }
        catch (Exception ex)
        {
            sender.Tell(new Status.Failure(ex));
        }
        finally
        {
            userContext.CurrentUser = null;
        }
    }

    private bool _ready;

    private void BecomeReadyIfLoading()
    {
        if (_ready)
        {
            return;
        }

        _ready = true;
        Become(Ready);
        Stash!.UnstashAll();
    }

    private static DomainResult Failure(string field, string message, Andor.Domain.Common.ValuesObjects.DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);

    private sealed record PreLoad;
}
