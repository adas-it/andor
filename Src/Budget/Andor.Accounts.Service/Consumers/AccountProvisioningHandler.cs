using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.Members;
using Andor.Authorizations.Domain;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Service.Consumers;

/// <summary>What the consumer must do with the queue message.</summary>
internal enum AccountProvisioningOutcome
{
    /// <summary>The personal account was created: complete the message.</summary>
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

/// <summary>
/// Creates the personal account of a newly provisioned user. Idempotent: a user that already belongs to an account
/// gets no second one, so a redelivered message is harmless.
/// </summary>
internal sealed class AccountProvisioningHandler(
    ICommandsCurrencyRepository currencies,
    ICommandsAccountRepository accounts,
    IAccountCommandsService commands,
    IMemberProfileRepository profiles,
    ILogger<AccountProvisioningHandler> logger)
{
    internal const string DefaultCurrencyIso = "BRL";
    internal const string FallbackAccountName = "Minha conta";

    public async Task<AccountProvisioningResult> HandleAsync(AccountProvisioningRequestedMessage? message, CancellationToken cancellationToken)
    {
        if (message is null || message.UserId == Guid.Empty)
        {
            return new(AccountProvisioningOutcome.DeadLetter, "Invalid account provisioning payload");
        }

        await KeepNameAsync(message, cancellationToken);

        if (await accounts.UserHasAnyAccountAsync(message.UserId, cancellationToken))
        {
            logger.LogInformation("User {UserId} already has an account; nothing to provision.", message.UserId);
            return new(AccountProvisioningOutcome.AlreadyProvisioned);
        }

        var currency = await currencies.GetByIsoAsync(DefaultCurrencyIso, cancellationToken);
        if (currency is null)
        {
            logger.LogWarning(
                "Default currency '{Iso}' has not been seeded yet; will retry the account of user {UserId}.",
                DefaultCurrencyIso, message.UserId);
            return new(AccountProvisioningOutcome.Retry, $"Default currency '{DefaultCurrencyIso}' not seeded");
        }

        var command = new CreateAccountCommand(
            AccountId.New(),
            AccountName(message.Name),
            "Conta pessoal criada automaticamente no cadastro",
            currency.Id,
            new ApplicationUser(message.UserId, "User", true, "TenantA"),
            cancellationToken);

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

    /// <summary>
    /// The member's display name ("lançado por", member lists) comes with this message too, so it does not depend on
    /// the Users topic subscription. Only a missing or "Membro" profile is written.
    /// </summary>
    private async Task KeepNameAsync(AccountProvisioningRequestedMessage message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.Name))
        {
            return;
        }

        try
        {
            var existing = (await profiles.GetManyAsync([message.UserId], cancellationToken)).GetValueOrDefault(message.UserId);
            if (existing is null || existing.Name == MemberProfile.Unknown)
            {
                await profiles.UpsertAsync(message.UserId, message.Name.Trim(), null, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not keep the member name of user {UserId}.", message.UserId);
        }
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
