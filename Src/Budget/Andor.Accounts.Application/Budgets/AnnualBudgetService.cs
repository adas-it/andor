using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Domain.SubCategories.Repositories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Budgets;

public interface IAnnualBudgetService
{
    /// <summary>The planned amounts of the year; version 0 and no lines when nothing was saved.</summary>
    Task<ApplicationResult<AnnualBudgetOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken);

    /// <summary>Replaces the whole year (optimistic concurrency on <see cref="SaveAnnualBudgetInput.Version"/>).</summary>
    Task<ApplicationResult<AnnualBudgetOutput?>> SaveAsync(AccountId accountId, int year, SaveAnnualBudgetInput input,
        ApplicationUser currentUser, CancellationToken cancellationToken);
}

public class AnnualBudgetService(
    ActorRegistry registry,
    IAccountQueriesRepository accounts,
    ICommandsAnnualBudgetRepository budgets,
    ICommandsSubCategoryRepository subCategories) : IAnnualBudgetService
{
    private readonly IActorRef _manager = registry.Get<AnnualBudgetManagerActor>();

    public async Task<ApplicationResult<AnnualBudgetOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken)
    {
        var account = await accounts.GetByIdAsync(accountId, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<AnnualBudgetOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        if (!AnnualBudget.IsYearInRange(year, account.StartYear?.Value, DateTime.UtcNow.Year))
        {
            return ApplicationResult<AnnualBudgetOutput?>.Failure([AccountErrors.BudgetYearOutOfRange()]);
        }

        var budget = await budgets.GetAsync(accountId, year, cancellationToken);
        return ApplicationResult<AnnualBudgetOutput?>.Success(Data: await ToOutputAsync(account, year, budget, cancellationToken));
    }

    public async Task<ApplicationResult<AnnualBudgetOutput?>> SaveAsync(AccountId accountId, int year, SaveAnnualBudgetInput input,
        ApplicationUser currentUser, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<AnnualBudgetOutput?>.Success();

        if ((input.Lines ?? []).Any(x => x is null || x.SubCategoryId == Guid.Empty))
        {
            return response.AddError(AccountErrors.BudgetSubCategoryNotInAccount());
        }

        var lines = (input.Lines ?? [])
            .Select(x => new AnnualBudgetLineValues(SubCategoryId.Load(x.SubCategoryId), x.Amounts ?? []))
            .ToList();

        var command = new SaveAnnualBudgetCommand(accountId, year, input.Version, lines, currentUser, cancellationToken);
        var (result, budget) = await _manager.Ask<(DomainResult, AnnualBudget?)>(command, cancellationToken);

        if (result.IsFailure)
        {
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        var account = await accounts.GetByIdAsync(accountId, cancellationToken);
        return response.SetData(await ToOutputAsync(account!, year, budget, cancellationToken));
    }

    private async Task<AnnualBudgetOutput> ToOutputAsync(Account account, int year, AnnualBudget? budget,
        CancellationToken cancellationToken)
    {
        var currency = account.Currency is { } c
            ? new CurrencyOutput(c.Id.ToString(), c.Name, c.Iso, c.Symbol)
            : null;

        if (budget == null)
        {
            return new AnnualBudgetOutput(year, 0, currency, null, null, []);
        }

        var usable = account.SubCategories
            .Where(x => x.SubCategory is { IsDeleted: false })
            .Select(x => x.SubCategoryId)
            .ToHashSet();

        // Lines of subcategories deleted after they were planned: shown read-only, labelled with their old name.
        var goneIds = budget.Lines.Select(x => x.SubCategoryId).Where(id => !usable.Contains(id)).ToList();
        var gone = (await subCategories.GetManyIncludingDeletedAsync(goneIds, cancellationToken))
            .ToDictionary(x => x.Id);

        var lines = budget.Lines
            .Select(line =>
            {
                if (usable.Contains(line.SubCategoryId))
                {
                    return new AnnualBudgetLineOutput(line.SubCategoryId.ToString(), [.. line.Amounts]);
                }

                gone.TryGetValue(line.SubCategoryId, out var sub);
                return new AnnualBudgetLineOutput(line.SubCategoryId.ToString(), [.. line.Amounts],
                    sub?.Name?.Value, sub?.CategoryId.ToString(), Deleted: true);
            })
            .ToList();

        return new AnnualBudgetOutput(year, budget.Version, currency, budget.UpdatedAt, budget.UpdatedBy?.ToString(), lines);
    }
}
