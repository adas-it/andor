using System.Net;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;
using Andor.Shared.Lookups;

namespace Andor.Communications.Application.Notifications;

public interface IContactService
{
    Task<ApplicationResult<NotificationAcceptedOutput?>> SendAsync(ContactInput input, Guid userId,
        CancellationToken cancellationToken);
}

/// <summary>Turns a "Contact us" message of a signed-in user into an e-mail to the team.</summary>
public class ContactService(
    ICommandsRecipientRepository recipientRepository,
    INotificationRequestService requestService) : IContactService
{
    public const string NotificationTypeKey = "contact_us";
    public const int SubjectMaxLength = 120;
    public const int MessageMaxLength = 4000;

    public async Task<ApplicationResult<NotificationAcceptedOutput?>> SendAsync(ContactInput input, Guid userId,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationAcceptedOutput?>.Success();

        // A subject is a mail header: one line.
        var subject = (input.Subject ?? string.Empty).ReplaceLineEndings(" ").Trim();
        var message = (input.Message ?? string.Empty).Trim();
        if (subject.Length is 0 or > SubjectMaxLength || message.Length is 0 or > MessageMaxLength)
        {
            return response.AddError(NotificationErrors.Validation().ChangeInnerMessage(
                $"Subject (up to {SubjectMaxLength}) and message (up to {MessageMaxLength}) are required."));
        }

        var sender = await recipientRepository.GetByIdAsync(RecipientId.Load(userId), cancellationToken);
        if (sender is null)
        {
            return response.AddError(RequestCommunicationErrors.RecipientNotFound());
        }

        // The body of the e-mail is HTML and templates replace text as it comes, so what people type is encoded.
        var values = new Dictionary<string, string>
        {
            ["<subject_text>"] = subject,
            ["<name>"] = WebUtility.HtmlEncode(sender.Name),
            ["<email>"] = WebUtility.HtmlEncode(sender.Email),
            ["<subject>"] = WebUtility.HtmlEncode(subject),
            ["<message>"] = WebUtility.HtmlEncode(message).ReplaceLineEndings("<br>"),
        };

        return await requestService.RequestAsync(new RequestNotificationInput(
            Type: NotificationTypeKey,
            RecipientEmail: EmailChannelSender.TeamAddress,
            ContentLanguage: Language.Portuguese.ISO,
            Values: values,
            Channels: [NotificationChannel.Email.Name],
            Trigger: "contact"), userId, cancellationToken);
    }
}
