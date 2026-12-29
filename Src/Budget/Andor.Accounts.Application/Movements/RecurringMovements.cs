using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Movements;

public interface IRecurringMovementQueries
{
    Task<RecurringMovement?> GetAsync(AccountId accountId, Guid recurrenceId, CancellationToken cancellationToken);

    /// <summary>Batch-loads recurrences by id for an account (single query for movement lists).</summary>
    Task<IReadOnlyDictionary<Guid, RecurringMovement>> GetManyAsync(AccountId accountId, IReadOnlyCollection<Guid> recurrenceIds,
        CancellationToken cancellationToken);

    /// <summary>Accounts that have at least one active recurrence (for the daily job).</summary>
    Task<IReadOnlyList<Guid>> AccountsWithActiveAsync(CancellationToken cancellationToken);

    /// <summary>Active recurrences of an account (single query).</summary>
    Task<IReadOnlyList<RecurringMovement>> ActiveByAccountAsync(AccountId accountId, CancellationToken cancellationToken);
}

public interface IRecurringMovementsService
{
    Task<ApplicationResult<RecurringMovementOutput?>> GetAsync(AccountId accountId, Guid recurrenceId, CancellationToken cancellationToken);

    Task<ApplicationResult<RecurringMovementOutput?>> StopAsync(AccountId accountId, Guid recurrenceId, ApplicationUser user,
        CancellationToken cancellationToken);

    /// <summary>Runs the generation for one account; returns how many movements changed.</summary>
    Task<int> GenerateAsync(AccountId accountId, CancellationToken cancellationToken);
}

public class RecurringMovementsService(ActorRegistry registry, IRecurringMovementQueries queries) : IRecurringMovementsService
{
    private readonly IActorRef _accountActor = registry.Get<AccountManagerActor>();

    public static MovementRepeatOutput RepeatOutput(RecurringMovement r, DateOnly occurrenceDate)
    {
        var rule = r.Rule;
        return new MovementRepeatOutput(
            r.Id,
            r.IsActive,
            r.EffectiveStartDate,
            occurrenceDate,
            RecurrenceRule.UnitCode(rule.Unit),
            rule.Every,
            rule.Weekdays,
            RecurrenceRule.MonthByCode(rule.MonthBy),
            rule.DayOfMonth,
            rule.WeekOrdinal is { } ord ? ord : null,
            rule.EndDate,
            rule.Count);
    }

    public static RecurringMovementOutput Output(RecurringMovement r)
        => new(r.Id.ToString(), r.Name, r.Description, r.Value, r.DayOfMonth, r.StartMonth.ToString("yyyy-MM"), r.EndMonth?.ToString("yyyy-MM"),
            r.IsActive, r.PaymentMethodId.ToString(), r.InvoiceCardId?.ToString(), r.SubCategoryId?.ToString(),
            r.Lines.Select(l => new RecurringLineOutput(l.SubCategoryId.ToString(), l.Value, l.Description)).ToList(),
            RepeatOutput(r, r.EffectiveStartDate));

    public async Task<ApplicationResult<RecurringMovementOutput?>> GetAsync(AccountId accountId, Guid recurrenceId,
        CancellationToken cancellationToken)
    {
        var recurrence = await queries.GetAsync(accountId, recurrenceId, cancellationToken);
        return recurrence is null
            ? ApplicationResult<RecurringMovementOutput?>.Failure([Contracts.Accounts.Responses.AccountErrors.RecurrenceNotFound()])
            : ApplicationResult<RecurringMovementOutput?>.Success().SetData(Output(recurrence));
    }

    public async Task<ApplicationResult<RecurringMovementOutput?>> StopAsync(AccountId accountId, Guid recurrenceId, ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<RecurringMovementOutput?>.Success();
        var (result, _) = await _accountActor.Ask<(DomainResult, int)>(
            new StopRecurringMovementCommand(accountId, recurrenceId, user, cancellationToken), cancellationToken);
        if (result.IsFailure)
        {
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        return await GetAsync(accountId, recurrenceId, cancellationToken);
    }

    public async Task<int> GenerateAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var (_, changed) = await _accountActor.Ask<(DomainResult, int)>(new GenerateRecurringMovementsCommand(accountId, cancellationToken),
            TimeSpan.FromMinutes(2), cancellationToken);
        return changed;
    }
}
