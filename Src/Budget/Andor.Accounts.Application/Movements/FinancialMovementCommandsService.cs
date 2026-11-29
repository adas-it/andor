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
    IMovementAttachmentsReader attachments) : IFinancialMovementCommandsService
{
    private readonly IActorRef _accountActor = registry.Get<AccountManagerActor>();

    public Task<ApplicationResult<FinancialMovementOutput?>> AddAsync(AddFinancialMovementCommand command) => RunAsync(command);

    public Task<ApplicationResult<FinancialMovementOutput?>> EditAsync(EditFinancialMovementCommand command) => RunAsync(command);

    public Task<ApplicationResult<FinancialMovementOutput?>> DeleteAsync(DeleteFinancialMovementCommand command) => RunAsync(command);

    public Task<ApplicationResult<FinancialMovementOutput?>> RestoreAsync(RestoreFinancialMovementCommand command) => RunAsync(command);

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

        var account = await accounts.GetByIdAsync(command.Id, command.CancellationToken);
        var files = await attachments.ListAsync([movement.Id.Value], command.CancellationToken);
        var output = (await builder.BuildAsync(account!, [movement], files, command.CancellationToken))[0];
        return response.SetData(output);
    }
}
