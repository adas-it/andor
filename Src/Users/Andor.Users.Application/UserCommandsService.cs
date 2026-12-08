using Andor.Foundation.Application;
using Andor.Foundation.Contracts.Results;
using Andor.Users.Application.Commands;
using Andor.Users.Application.Interfaces;
using Andor.Users.Application.Messages;
using Andor.Shared.Lookups;
using Andor.Users.Contracts.Requests;
using Andor.Users.Contracts.Responses;
using Andor.Users.Domain.Users;
using Andor.Users.Domain.Users.Repositories;
using Andor.Users.Domain.Users.ValueObjects;

namespace Andor.Users.Application;

public class UserCommandsService(
    ICommandsUserRepository repository,
    IUserValidator validator,
    IMessageSenderInterface messageSender) : IUserCommandsService
{
    public async Task<ApplicationResult<UserPreferencesOutput?>> CreateUserAsync(CreateUserCommand command)
    {
        var response = ApplicationResult<UserPreferencesOutput?>.Success();

        var existing = await repository.GetByIdAsync(command.Id, command.CancellationToken);

        if (existing is not null)
        {
            await RequestProvisioningAsync(command, existing.ToUserPreferencesOutput());
            return response.SetData(existing.ToUserPreferencesOutput());
        }

        var (result, user) = await User.NewAsync(
            command.Id,
            command.Email,
            command.FirstName,
            command.LastName,
            command.PreferredCurrencyId,
            command.PreferredLanguageId,
            command.MarketingOptIn,
            command.TermsAndConditionsAccepted,
            command.PrivacyPolicyAccepted,
            validator,
            command.CancellationToken,
            command.Country);

        if (result.IsFailure || user is null)
        {
            foreach (var _ in result.Errors)
            {
                response.AddError(Errors.Validation());
            }

            return response;
        }

        await repository.PersistAsync(user, command.CancellationToken);

        await RequestProvisioningAsync(command, user.ToUserPreferencesOutput());

        return response.SetData(user.ToUserPreferencesOutput());
    }

    public async Task<ApplicationResult<UserPreferencesOutput?>> UpdateUserAsync(Guid userId, UpdateUserInput input,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<UserPreferencesOutput?>.Success();

        if (userId == Guid.Empty)
        {
            return response.AddError(Errors.NotAuthorized());
        }

        var user = await repository.GetByIdAsync(UserId.Load(userId), cancellationToken);
        if (user is null)
        {
            // BaseController answers 404 for a success without data.
            return response;
        }

        var currencyId = input.PreferredCurrencyId is { } currency && currency != Guid.Empty
            ? currency
            : user.PreferredCurrencyId;
        var languageId = input.PreferredLanguageId is { } language && language != Guid.Empty
            ? language
            : user.PreferredLanguageId;

        var unknownCurrency = currencyId != Guid.Empty && Currency.GetAll().All(c => c.Id != currencyId);
        var unknownLanguage = languageId != Guid.Empty && Language.GetAll().All(l => l.Id != languageId);
        if (unknownCurrency || unknownLanguage)
        {
            return response.AddError(Errors.Validation());
        }

        var result = user.Update(input.FirstName, input.LastName, currencyId, languageId, input.Phone, input.Birthday, input.Country);
        if (result.IsFailure)
        {
            foreach (var _ in result.Errors)
            {
                response.AddError(Errors.Validation());
            }

            return response;
        }

        // The User context's Outbox publishes UserUpdatedDomainEvent on the Users topic in the same save.
        await repository.PersistAsync(user, cancellationToken);

        return response.SetData(user.ToUserPreferencesOutput());
    }

    // The User aggregate itself has no opinion on Identity credentials or a default Account —
    // those are this module's downstream neighbors, requested here (not raised as a User domain
    // event) since they're this orchestration's job, not the aggregate's. Re-requesting on an
    // already-provisioned User is intentional: it lets a retried call still nudge Identity/Accounts
    // if their own step didn't complete the first time, since both consumers are idempotent.
    private async Task RequestProvisioningAsync(CreateUserCommand command, UserPreferencesOutput user)
    {
        var name = $"{command.FirstName} {command.LastName}".Trim();

        await messageSender.QueueSendAsync(
            "IdentityProvisioning",
            new IdentityProvisioningRequested(
                user.Id, user.Email, name, command.PasswordSetupTicketHash, command.PasswordSetupTicketExpiresAt),
            $"identity-{user.Id:N}",
            command.CancellationToken);

        await messageSender.QueueSendAsync(
            "AccountProvisioning",
            new AccountProvisioningRequested(user.Id, user.Email, name, command.InviteId, command.SkipPersonalAccount,
                command.Country),
            $"account-{user.Id:N}",
            command.CancellationToken);
    }
}
