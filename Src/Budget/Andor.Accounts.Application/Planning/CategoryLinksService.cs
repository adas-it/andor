using Andor.Accounts.Application.Commands;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Domain.CategoryLinks;
using Andor.Accounts.Domain.CategoryLinks.Repositories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Planning;

public interface ICategoryLinksService
{
    Task<ApplicationResult<CategoryLinksOutput?>> GetAsync(AccountId accountId, int year, int month, CancellationToken cancellationToken);

    Task<ApplicationResult<CategoryLinksOutput?>> SaveAsync(AccountId accountId, int year, int month, SaveCategoryLinksInput input, CancellationToken cancellationToken);
}

public sealed class CategoryLinksService(
    IAccountQueriesRepository accounts,
    ICommandsAnnualBudgetRepository budgets,
    ICategoryLinkRepository linksRepository) : ICategoryLinksService
{
    public async Task<ApplicationResult<CategoryLinksOutput?>> GetAsync(AccountId accountId, int year, int month, CancellationToken cancellationToken)
    {
        var clampedMonth = Math.Clamp(month, 1, 12);
        var account = await accounts.GetPartialAsync(accountId, AccountParts.SubCategories | AccountParts.Categories, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<CategoryLinksOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var planned = await PlannedMonthlyBySubCategoryAsync(accountId, year, clampedMonth, cancellationToken);
        var links = await linksRepository.GetByAccountAsync(accountId, cancellationToken);
        return ApplicationResult<CategoryLinksOutput?>.Success(Data: BuildOutput(account, year, clampedMonth, links, planned));
    }

    public async Task<ApplicationResult<CategoryLinksOutput?>> SaveAsync(AccountId accountId, int year, int month, SaveCategoryLinksInput input, CancellationToken cancellationToken)
    {
        var clampedMonth = Math.Clamp(month, 1, 12);
        var account = await accounts.GetPartialAsync(accountId, AccountParts.SubCategories | AccountParts.Categories, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<CategoryLinksOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var validSubCategories = account.SubCategories
            .Where(x => x.SubCategory is { IsDeleted: false })
            .Select(x => x.SubCategoryId)
            .ToHashSet();

        var planned = await PlannedMonthlyBySubCategoryAsync(accountId, year, clampedMonth, cancellationToken);

        var values = (input.Links ?? [])
            .Select(x => new CategoryLinkValues(
                x.Id,
                SubCategoryId.Load(x.SubCategoryId),
                x.AssetId,
                x.GoalId,
                x.PlannedMonthlyAmount))
            .ToList();

        var (validation, built) = CategoryLink.BuildSet(accountId, values, validSubCategories, planned);
        if (validation.IsFailure)
        {
            var response = ApplicationResult<CategoryLinksOutput?>.Success();
            await HandleAccountResult.HandleResultAccount(validation, response);
            return response;
        }

        await linksRepository.ReplaceAsync(accountId, built, cancellationToken);
        var saved = ApplicationResult<CategoryLinksOutput?>.Success(Data: BuildOutput(account, year, clampedMonth, built, planned));
        if (validation.Warnings.Count > 0)
        {
            await HandleAccountResult.HandleResultAccount(validation, saved);
        }

        return saved;
    }

    private async Task<Dictionary<SubCategoryId, decimal>> PlannedMonthlyBySubCategoryAsync(
        AccountId accountId, int year, int month, CancellationToken cancellationToken)
    {
        var budget = await budgets.GetAsync(accountId, year, cancellationToken);
        if (budget is null)
        {
            return [];
        }

        return budget.Lines.ToDictionary(
            l => l.SubCategoryId,
            l => l.Amounts[month - 1]);
    }

    private static CategoryLinksOutput BuildOutput(
        Domain.Accounts.Account account,
        int year,
        int month,
        IReadOnlyList<CategoryLink> links,
        IReadOnlyDictionary<SubCategoryId, decimal> planned)
    {
        var subLookup = account.SubCategories
            .Where(x => x.SubCategory is not null)
            .ToDictionary(x => x.SubCategoryId, x => x.SubCategory!);

        var items = links.Select(l =>
        {
            subLookup.TryGetValue(l.SubCategoryId, out var sub);
            planned.TryGetValue(l.SubCategoryId, out var subPlanned);
            return new CategoryLinkOutput(
                l.Id,
                l.SubCategoryId.Value,
                sub?.Name?.Value ?? string.Empty,
                sub?.CategoryId.Value ?? Guid.Empty,
                sub?.Category?.Name?.Value ?? string.Empty,
                subPlanned,
                l.AssetId,
                l.GoalId,
                l.PlannedMonthlyAmount);
        }).ToList();

        return new CategoryLinksOutput(year, month, items);
    }
}
