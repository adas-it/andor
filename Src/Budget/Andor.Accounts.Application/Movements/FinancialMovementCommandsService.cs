using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Movements;

public interface IFinancialMovementCommandsService
{
    Task<ApplicationResult<FinancialMovementOutput?>> AddAsync(AddFinancialMovementCommand command);
    Task<ApplicationResult<FinancialMovementOutput?>> EditAsync(EditFinancialMovementCommand command);
    Task<ApplicationResult<FinancialMovementOutput?>> EditPayslipAsync(EditPayslipCommand command);
    Task<ApplicationResult<FinancialMovementOutput?>> PatchAsync(PatchFinancialMovementCommand command);
    Task<ApplicationResult<FinancialMovementOutput?>> DeleteAsync(DeleteFinancialMovementCommand command);
    Task<ApplicationResult<FinancialMovementOutput?>> RestoreAsync(RestoreFinancialMovementCommand command);
    Task<ApplicationResult<FinancialMovementOutput?>> RevertEditAsync(RevertFinancialMovementEditCommand command);

    /// <summary>Attachment commands (rows + history), answered with the movement.</summary>
    Task<ApplicationResult<FinancialMovementOutput?>> RunAttachmentAsync(ICommands<AccountId> command);
}

/// <summary>Movement commands through the account actor, answered with the full list item.</summary>
public class FinancialMovementCommandsService(
    ActorRegistry registry,
    IAccountQueriesRepository accounts,
    IMovementOutputBuilder builder,
    IMovementAttachmentsReader attachments,
    Entitlements.IHistoryWindowService history,
    Domain.FinancialMovements.Repositories.IFinancialMovementQueriesRepository movements) : IFinancialMovementCommandsService
{
    private readonly IActorRef _accountActor = registry.Get<AccountManagerActor>();

    /// <summary>
    /// Spec avisos-limite §1d: no writes in months out of the plan's history (the new date, and the current one of an
    /// existing movement). Null when allowed.
    /// </summary>
    private async Task<ApplicationResult<FinancialMovementOutput?>?> LockedAsync(AccountId accountId, DateTime? newDate,
        Domain.FinancialMovements.ValueObjects.FinancialMovementId? existing, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.None, cancellationToken);
        if (account is null)
        {
            return null;
        }

        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        if (window.IsUnlimited)
        {
            return null;
        }

        var current = existing is { } id ? (await movements.GetAnyAsync(accountId, id, cancellationToken))?.Date : null;
        var locked = (newDate is { } d && window.IsLocked(d)) || (current is { } c && window.IsLocked(c));
        return locked
            ? ApplicationResult<FinancialMovementOutput?>.Failure([Contracts.Accounts.Responses.AccountErrors.HistoryLocked()])
            : null;
    }

    public async Task<ApplicationResult<FinancialMovementOutput?>> AddAsync(AddFinancialMovementCommand command)
        => await LockedAsync(command.Id, command.Data.Date, null, command.CancellationToken) ?? await RunAsync(command);

    public async Task<ApplicationResult<FinancialMovementOutput?>> EditAsync(EditFinancialMovementCommand command)
        => await LockedAsync(command.Id, command.Data.Date, command.FinancialMovementId, command.CancellationToken) ?? await RunAsync(command);

    public async Task<ApplicationResult<FinancialMovementOutput?>> EditPayslipAsync(EditPayslipCommand command)
        => await LockedAsync(command.Id, command.Date, command.FinancialMovementId, command.CancellationToken) ?? await RunAsync(command);

    public async Task<ApplicationResult<FinancialMovementOutput?>> PatchAsync(PatchFinancialMovementCommand command)
        => await LockedAsync(command.Id, command.Date?.ToDateTime(TimeOnly.MinValue), command.FinancialMovementId,
            command.CancellationToken) ?? await RunAsync(command);

    public async Task<ApplicationResult<FinancialMovementOutput?>> DeleteAsync(DeleteFinancialMovementCommand command)
        => await LockedAsync(command.Id, null, command.FinancialMovementId, command.CancellationToken) ?? await RunAsync(command);

    public async Task<ApplicationResult<FinancialMovementOutput?>> RestoreAsync(RestoreFinancialMovementCommand command)
        => await LockedAsync(command.Id, null, command.FinancialMovementId, command.CancellationToken) ?? await RunAsync(command);

    public Task<ApplicationResult<FinancialMovementOutput?>> RevertEditAsync(RevertFinancialMovementEditCommand command) => RunAsync(command);

    public Task<ApplicationResult<FinancialMovementOutput?>> RunAttachmentAsync(ICommands<AccountId> command) => RunAsync(command);

    private async Task<ApplicationResult<FinancialMovementOutput?>> RunAsync(ICommands<AccountId> command)
    {
        var response = ApplicationResult<FinancialMovementOutput?>.Success();
        var (result, movement) = await _accountActor.Ask<(DomainResult, FinancialMovement?)>(command, command.CancellationToken);

        if (result.IsFailure)
        {
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        if (movement == null)
        {
            return response;
        }

        var account = await accounts.GetPartialAsync(command.Id, AccountParts.Classification, command.CancellationToken);
        var files = await attachments.ListAsync([movement.Id.Value], command.CancellationToken);
        var output = (await builder.BuildAsync(account!, [movement], files, command.CancellationToken))[0];
        if (command is AddFinancialMovementCommand && output.Transfer?.FeeMovementId is { } fee)
        {
            output.FeeId = Guid.Parse(fee);
        }

        return response.SetData(output);
    }
}
