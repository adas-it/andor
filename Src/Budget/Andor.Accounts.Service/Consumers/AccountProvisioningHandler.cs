using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Application.Invites;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Service.Consumers;

/// <summary>What the consumer must do with the queue message.</summary>
internal enum AccountProvisioningOutcome
{
    /// <summary>The personal account was created and/or the invite accepted: complete the message.</summary>
    Created,

    /// <summary>The user already has an account (redelivery or duplicate): complete the message.</summary>
    AlreadyProvisioned,

    /// <summary>Something that may resolve by itself (e.g. the default currency not seeded yet): abandon, so Service
    /// Bus delivers it again and dead-letters it after the queue's max delivery count.</summary>
    Retry,

    /// <summary>Retrying will not help (bad payload, domain rejected the account): dead-letter it now.</summary>
    DeadLetter,
}

internal sealed record AccountProvisioningResult(AccountProvisioningOutcome Outcome, string? Reason = null);

/// <summary>Creates the personal account of a newly provisioned user. Only that.</summary>
internal sealed class PersonalAccountProvisioner(
    ICommandsCurrencyRepository currencies,
    ICommandsAccountRepository accounts,
    IAccountCommandsService commands,
    ILogger<PersonalAccountProvisioner> logger)
{
    public async Task<AccountProvisioningResult> ProvisionAsync(AccountProvisioningRequestedMessage message,
        CancellationToken cancellationToken)
    {
        if (await accounts.UserHasAnyAccountAsync(message.UserId, cancellationToken))
        {
            logger.LogInformation("User {UserId} already has an account; nothing to provision.", message.UserId);
            return new(AccountProvisioningOutcome.AlreadyProvisioned);
        }

        var country = Countries.Normalize(message.Country) ?? Countries.Brazil;
        var currencyIso = Countries.CurrencyOf(country);
        var currency = await currencies.GetByIsoAsync(currencyIso, cancellationToken);
        if (currency is null)
        {
            logger.LogWarning(
                "Default currency '{Iso}' has not been seeded yet; will retry the account of user {UserId}.",
                currencyIso, message.UserId);
            return new(AccountProvisioningOutcome.Retry, $"Default currency '{currencyIso}' not seeded");
        }

        var command = new CreateAccountCommand(
            AccountId.New(),
            AccountProvisioningHandler.AccountName(message.Name),
            "Conta pessoal criada automaticamente no cadastro",
            currency.Id,
            new ApplicationUser(message.UserId, "User", true, "TenantA"),
            cancellationToken,
            country);

        var result = await commands.CreateAccountAsync(command);
        if (result.IsFailure)
        {
            var codes = string.Join(", ", result.Errors.Select(e => $"{e.Code}: {e.Message}"));
            logger.LogError("Could not create the personal account of user {UserId}: {Errors}", message.UserId, codes);
            return new(AccountProvisioningOutcome.DeadLetter, $"Account creation rejected: {codes}");
        }

        logger.LogInformation("Personal account {AccountId} created for user {UserId}.", result.Data?.Id, message.UserId);
        return new(AccountProvisioningOutcome.Created);
    }
}

/// <summary>Accepts a sign-up invite for a newly provisioned user. Only that.</summary>
internal sealed class SignupInviteAcceptor(
    IInviteReadRepository invites,
    IAccountCommandsService commands,
    ILogger<SignupInviteAcceptor> logger)
{
    public async Task<AccountProvisioningResult> AcceptAsync(Guid userId, Guid inviteId, CancellationToken cancellationToken)
    {
        var accountId = await invites.AccountOfAsync(inviteId, cancellationToken);
        if (accountId is null)
        {
            logger.LogError("Invite {InviteId} of user {UserId} was not found (or its account was deleted).", inviteId, userId);
            return new(AccountProvisioningOutcome.DeadLetter, "Invite not found");
        }

        var result = await commands.AcceptInviteOnSignupAsync(new AcceptInviteOnSignupCommand(
            AccountId.Load(accountId.Value),
            InviteId.Load(inviteId),
            userId,
            new ApplicationUser(userId, "User", true, "TenantA"),
            cancellationToken));
        if (result.IsFailure)
        {
            var codes = string.Join(", ", result.Errors.Select(e => $"{e.Code}: {e.Message}"));
            logger.LogError("Could not accept invite {InviteId} for user {UserId}: {Errors}", inviteId, userId, codes);
            return new(AccountProvisioningOutcome.DeadLetter, $"Invite acceptance rejected: {codes}");
        }

        logger.LogInformation("Invite {InviteId} accepted for user {UserId} in account {AccountId}.", inviteId, userId, accountId);
        return new(AccountProvisioningOutcome.Created);
    }
}

/// <summary>
/// Coordinates account provisioning messages by delegating personal-account creation to
/// <see cref="PersonalAccountProvisioner"/> and sign-up invite acceptance to <see cref="SignupInviteAcceptor"/>.
/// Member profile synchronization is handled separately by <see cref="MemberProfileSyncConsumer"/>.
/// </summary>
internal sealed class AccountProvisioningHandler(
    PersonalAccountProvisioner personalAccounts,
    SignupInviteAcceptor inviteAcceptor)
{
    internal const string FallbackAccountName = "Minha conta";

    public async Task<AccountProvisioningResult> HandleAsync(AccountProvisioningRequestedMessage? message, CancellationToken cancellationToken)
    {
        if (message is null || message.UserId == Guid.Empty)
        {
            return new(AccountProvisioningOutcome.DeadLetter, "Invalid account provisioning payload");
        }

        var personal = message.SkipPersonalAccount
            ? new AccountProvisioningResult(AccountProvisioningOutcome.Created)
            : await personalAccounts.ProvisionAsync(message, cancellationToken);

        if (message.InviteId is not { } inviteId || personal.Outcome is AccountProvisioningOutcome.Retry or AccountProvisioningOutcome.DeadLetter)
        {
            return personal;
        }

        return await inviteAcceptor.AcceptAsync(message.UserId, inviteId, cancellationToken);
    }

    /// <summary>"Conta de {name}", kept inside <see cref="Name"/>'s length limits.</summary>
    internal static string AccountName(string? userName)
    {
        var trimmed = userName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return FallbackAccountName;
        }

        var name = $"Conta de {trimmed}";
        return name.Length <= Name.MaxLength ? name : name[..Name.MaxLength].TrimEnd();
    }
}
