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
    ICommandsSubCategoryRepository subCategories,
    Entitlements.IHistoryWindowService history) : IAnnualBudgetService
{
    /// <summary>Locked months go out as 0 (values never leave the server) with <c>LockedMonths</c>.</summary>
    private async Task<AnnualBudgetOutput> LockAsync(Account account, AnnualBudgetOutput output, CancellationToken cancellationToken)
    {
        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        var locked = window.LockedMonths(output.Year);
        if (locked.Count == 0)
        {
            return output;
        }

        return output with
        {
            LockedMonths = locked,
            Lines = output.Lines.Select(l => l with { Amounts = l.Amounts.Select((v, i) => locked.Contains(i + 1) ? 0 : v).ToArray() }).ToList(),
        };
    }

    private readonly IActorRef _manager = registry.Get<AnnualBudgetManagerActor>();

    public async Task<ApplicationResult<AnnualBudgetOutput?>> GetAsync(AccountId accountId, int year, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Currency | AccountParts.SubCategories,
            cancellationToken);
        if (account == null)
        {
            return ApplicationResult<AnnualBudgetOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        if (!AnnualBudget.IsYearInRange(year, account.StartYear?.Value, DateTime.UtcNow.Year))
        {
            return ApplicationResult<AnnualBudgetOutput?>.Failure([AccountErrors.BudgetYearOutOfRange()]);
        }

        var budget = await budgets.GetAsync(accountId, year, cancellationToken);
        return ApplicationResult<AnnualBudgetOutput?>.Success(
            Data: await LockAsync(account, await ToOutputAsync(account, year, budget, cancellationToken), cancellationToken));
    }

    /// <summary>Locked months (spec avisos-limite 1d) went out as 0: keeps what is stored for them, never the zeros sent back.</summary>
    private async Task<List<AnnualBudgetLineValues>> KeepLockedMonthsAsync(AccountId accountId, int year, List<AnnualBudgetLineValues> lines,
        CancellationToken cancellationToken)
    {
        var owner = await accounts.GetPartialAsync(accountId, AccountParts.None, cancellationToken);
        var locked = owner is null ? [] : (await history.ForBillingOwnerAsync(owner.BillingOwnerUserId, cancellationToken)).LockedMonths(year);
        if (locked.Count == 0)
        {
            return lines;
        }

        var stored = (await budgets.GetAsync(accountId, year, cancellationToken))?.Lines.ToDictionary(l => l.SubCategoryId, l => l.Amounts.ToArray())
                     ?? [];
        // the lines not sent that have something stored in a locked month stay, with only those months
        var untouched = stored
            .Where(kv => lines.All(l => l.SubCategoryId != kv.Key) && locked.Any(m => kv.Value.Length == 12 && kv.Value[m - 1] != 0))
            .Select(kv => new AnnualBudgetLineValues(kv.Key, kv.Value.Select((v, i) => locked.Contains(i + 1) ? v : 0).ToArray()));
        return lines
            .Select(l => WithStoredMonths(l, stored.GetValueOrDefault(l.SubCategoryId) ?? new decimal[12], locked))
            .Concat(untouched)
            .ToList();
    }

    private static AnnualBudgetLineValues WithStoredMonths(AnnualBudgetLineValues line, decimal[] stored, IReadOnlyList<int> months)
    {
        var amounts = line.Amounts.ToArray();
        if (amounts.Length == 12)
        {
            foreach (var m in months)
            {
                amounts[m - 1] = stored.Length == 12 ? stored[m - 1] : 0;
            }
        }

        return line with { Amounts = amounts };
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
            .Select(x => new AnnualBudgetLineValues(SubCategoryId.Load(x.SubCategoryId), x.Amounts ?? [], x.OpeningReserve))
            .ToList();

        lines = await KeepLockedMonthsAsync(accountId, year, lines, cancellationToken);

        var command = new SaveAnnualBudgetCommand(accountId, year, input.Version, lines, currentUser, cancellationToken);
        var (result, budget) = await _manager.Ask<(DomainResult, AnnualBudget?)>(command, cancellationToken);

        if (result.IsFailure)
        {
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        var account = await accounts.GetPartialAsync(accountId, AccountParts.Currency | AccountParts.SubCategories, cancellationToken);
        return response.SetData(await ToOutputAsync(account!, year, budget, cancellationToken));
    }

    private async Task<AnnualBudgetOutput> ToOutputAsync(Account account, int year, AnnualBudget? budget,
        CancellationToken cancellationToken)
    {
        var currency = account.Currency is { } c
            ? new CurrencyOutput(c.Id.ToString(), c.Name.Value ?? string.Empty, c.Iso, c.Symbol)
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
                    return new AnnualBudgetLineOutput(line.SubCategoryId.ToString(), [.. line.Amounts], OpeningReserve: line.OpeningReserve);
                }

                gone.TryGetValue(line.SubCategoryId, out var sub);
                return new AnnualBudgetLineOutput(line.SubCategoryId.ToString(), [.. line.Amounts],
                    sub?.Name?.Value, sub?.CategoryId.ToString(), Deleted: true, OpeningReserve: line.OpeningReserve);
            })
            .ToList();

        return new AnnualBudgetOutput(year, budget.Version, currency, budget.UpdatedAt, budget.UpdatedBy?.ToString(), lines);
    }
}
