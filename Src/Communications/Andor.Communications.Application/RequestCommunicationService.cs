using Andor.Authorizations.Domain;
using Andor.Communications.Application.Commands;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;
using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.Application;

/// <summary>
/// Keeps the pre-Notification contracts working on top of the Notification model:
/// a "rule" is a <see cref="NotificationType"/>, a template "title" is its variant and the "partner"
/// is the channel. Used by the legacy /v1/Communications routes and the "request-communication" queue.
/// </summary>
public class RequestCommunicationService(
    INotificationRequestService notificationRequestService,
    // Resolved lazily: only CreateRuleAsync needs it, and it depends on the actor system, which the
    // Service Bus function host (legacy sends only) does not run.
    IServiceProvider serviceProvider,
    ICommandsNotificationTypeRepository typeRepository) : IRequestCommunicationService
{
    public const string LegacyTrigger = "request-communication";

    public Task<ApplicationResult<object?>> RequestAsync(RequestCommunicationInput input,
        CancellationToken cancellationToken)
        => RequestAsync(input, null, cancellationToken);

    public async Task<ApplicationResult<object?>> RequestAsync(RequestCommunicationInput input, string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<object?>.Success();

        var result = await notificationRequestService.RequestAsync(
            new RequestNotificationInput(
                TypeId: input.RuleId,
                UserId: input.UserId,
                RecipientEmail: input.RecipientEmail,
                ContentLanguage: input.ContentLanguage,
                Values: input.Values,
                Variant: input.TemplateTitle,
                IdempotencyKey: idempotencyKey,
                Trigger: LegacyTrigger),
            Guid.Empty,
            cancellationToken);

        if (result.IsFailure)
        {
            response.AddErrors(result.Errors.Select(ToLegacyError).ToList());
        }

        return response;
    }

    public async Task<ApplicationResult<object?>> SendAsync(SendNotificationInput input, string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<object?>.Success();

        var result = await notificationRequestService.RequestAsync(
            new RequestNotificationInput(
                TypeId: input.RuleId,
                RecipientEmail: input.RecipientEmail,
                ContentLanguage: input.ContentLanguage,
                Values: input.Values,
                Variant: input.TemplateTitle,
                IdempotencyKey: idempotencyKey,
                Trigger: LegacyTrigger,
                RecipientId: input.RecipientId),
            Guid.Empty,
            dispatchInline: true,
            cancellationToken);

        if (result.IsFailure)
        {
            return response.AddErrors(result.Errors.Select(ToLegacyError).ToList());
        }

        var accepted = result.Data!;
        if (accepted.Deliveries.Count != 0 && accepted.Deliveries.All(d => d.Status == "skipped"))
        {
            return response.AddError(RuleErrors.RuleNotFound()
                .ChangeInnerMessage(string.Join("; ", accepted.Deliveries.Select(d => d.LastError))));
        }

        if (accepted.Deliveries.Any(d => d.Status is "failed" or "pending"))
        {
            return response.AddError(RuleErrors.NotificationNotSent());
        }

        return response;
    }

    public async Task<ApplicationResult<RuleOutput?>> CreateRuleAsync(CreateRuleInput input, ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<RuleOutput?>.Success();

        var drafts = new List<NotificationTemplateDraft>();
        foreach (var t in input.Templates ?? [])
        {
            var channel = ChannelFromPartner(t.Partner);
            if (channel is null)
            {
                return response.AddError(RuleErrors.RuleValidation()
                    .ChangeInnerMessage($"Unknown partner '{t.Partner}'."));
            }

            drafts.Add(new NotificationTemplateDraft(channel, t.Title, t.ContentLanguage, t.Title, t.Value, false));
        }

        var key = await UniqueKeyAsync(input.Name, cancellationToken);
        var channels = drafts.Select(d => d.Channel).Distinct().ToList();
        if (channels.Count == 0)
        {
            channels.Add(NotificationChannel.Email);
        }

        var typeCommandsService = serviceProvider.GetRequiredService<INotificationTypeCommandsService>();
        var result = await typeCommandsService.CreateAsync(
            new CreateNotificationTypeInput(key, input.Name, input.Type, channels.Select(c => c.Name).ToList()),
            drafts, input.Force, user, cancellationToken);

        if (result.IsFailure || result.Data is null)
        {
            return response.AddErrors(result.Errors.Select(ToLegacyError).ToList());
        }

        var data = result.Data;
        return response.SetData(new RuleOutput(data.Id, data.Name, data.Category, data.CreatedAt));
    }

    /// <summary>Partner 1 (in-house SMTP) and 2 (SendGrid) were email; 3 (push) stored an in-app message.</summary>
    public static NotificationChannel? ChannelFromPartner(int partner) => partner switch
    {
        1 or 2 => NotificationChannel.Email,
        3 => NotificationChannel.InApp,
        _ => null,
    };

    public static string KeyFromName(string? name)
    {
        var builder = new StringBuilder();
        foreach (var ch in (name ?? string.Empty).Trim().ToLowerInvariant())
        {
            builder.Append(ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch : '_');
        }

        var key = builder.ToString().Trim('_');
        while (key.Contains("__"))
        {
            key = key.Replace("__", "_");
        }

        if (key.Length > 48)
        {
            key = key[..48].TrimEnd('_');
        }

        return key.Length == 0 ? $"type_{Guid.NewGuid():N}"[..13] : key;
    }

    private async Task<string> UniqueKeyAsync(string? name, CancellationToken cancellationToken)
    {
        var key = KeyFromName(name);
        return await typeRepository.KeyExistsAsync(key, cancellationToken)
            ? $"{key}_{Guid.NewGuid():N}"[..(key.Length + 9)]
            : key;
    }

    private static ErrorModel ToLegacyError(ErrorModel error)
    {
        if (error.Code == NotificationErrors.TypeNotFound().Code)
        {
            return RuleErrors.RuleNotFound();
        }

        if (error.Code == NotificationErrors.Validation().Code
            || error.Code == NotificationErrors.DuplicateKey().Code
            || error.Code == NotificationErrors.DuplicateTemplate().Code)
        {
            return RuleErrors.RuleValidation().ChangeInnerMessage(error.InnerMessage);
        }

        if (error.Code == NotificationErrors.ActionNotAllowed().Code)
        {
            return RuleErrors.ActionNotAllowed();
        }

        return error;
    }
}
