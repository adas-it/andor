using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Movements;

public interface IMovementLookupService
{
    /// <summary>The movements of these ids (deleted ones included, flagged), in the list format. At most 100.</summary>
    Task<ApplicationResult<List<FinancialMovementOutput>?>> SummariesAsync(AccountId accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);

    /// <summary>Recent movements (last <paramref name="days"/> days, by name) to link in the chat.</summary>
    Task<ApplicationResult<List<FinancialMovementOutput>?>> PickerAsync(AccountId accountId, string? q, int days, CancellationToken cancellationToken);
}

/// <summary>Spec chat-conta §1: what the Chat module reads of the movements, never copied into its own database.</summary>
public sealed class MovementLookupService(
    IAccountQueriesRepository accounts,
    IFinancialMovementQueriesRepository movements,
    IMovementOutputBuilder builder,
    IMovementAttachmentsReader attachments) : IMovementLookupService
{
    public async Task<ApplicationResult<List<FinancialMovementOutput>?>> SummariesAsync(AccountId accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<List<FinancialMovementOutput>?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var found = new List<Domain.FinancialMovements.FinancialMovement>();
        foreach (var id in ids.Distinct().Take(100))
        {
            if (await movements.GetAnyAsync(accountId, FinancialMovementId.Load(id), cancellationToken) is { } movement)
            {
                found.Add(movement);
            }
        }

        var files = await attachments.ListAsync(found.Select(x => x.Id.Value).ToList(), cancellationToken);
        return ApplicationResult<List<FinancialMovementOutput>?>.Success(Data: await builder.BuildAsync(account, found, files, cancellationToken));
    }

    public async Task<ApplicationResult<List<FinancialMovementOutput>?>> PickerAsync(AccountId accountId, string? q, int days,
        CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<List<FinancialMovementOutput>?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var since = DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 366));
        var found = await movements.SearchByNameAsync(accountId, q?.Trim() ?? string.Empty, since, 30, cancellationToken);
        return ApplicationResult<List<FinancialMovementOutput>?>.Success(Data: await builder.BuildAsync(account, found, null, cancellationToken));
    }
}
