using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Queries;

/// <summary>Categories of the account with their effective names/icons and subcategory count. No items = empty list.</summary>
public class AccountCategoriesQueriesService(IAccountQueriesRepository accountQueriesRepository,
    ICurrentUserService currentUserService) : IAccountCategoriesQueriesService
{
    public async Task<ApplicationResult<ListCategoriesOutput?>> GetByAccountIdAndCategoryAsync(ListCategoriesQuery query, CancellationToken cancellationToken)
    {
        var user = currentUserService.GetCurrentUser();
        var account = await accountQueriesRepository.GetPartialForMemberAsync(query.AccountId, user.UserId,
            AccountParts.Categories | AccountParts.SubCategories, cancellationToken);

        if (account == null)
        {
            return ApplicationResult<ListCategoriesOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12224),
                $"Account with ID '{query.AccountId}' not found or user does not have access.")]);
        }

        var items = account.ActiveCategories()
            .Where(x => query.IncludeInactive || x.IsActive)
            .Select(x => x.ToCategoryOutput(account))
            .Where(x => x.Name.Contains(query.Search ?? string.Empty, StringComparison.OrdinalIgnoreCase));

        if (query.Type.HasValue)
        {
            items = items.Where(x => x.Type.Key == query.Type.Value);
        }

        items = query.Order == SearchOrder.Desc
            ? items.OrderByDescending(x => x.Name)
            : items.OrderBy(x => x.Order ?? int.MaxValue).ThenBy(x => x.Name);

        var categories = items.ToList();
        var output = new ListCategoriesOutput(query.Page, query.PerPage, categories.Count,
            categories.Skip(query.Page * query.PerPage).Take(query.PerPage).ToList());

        return ApplicationResult<ListCategoriesOutput?>.Success().SetData(output);
    }

    public async Task<ApplicationResult<CategoryOutput?>> GetByAccountIdAndCategoryIdAsync(AccountId accountId, CategoryId categoryId, CancellationToken cancellationToken)
    {
        var user = currentUserService.GetCurrentUser();
        var account = await accountQueriesRepository.GetPartialForMemberAsync(accountId, user.UserId,
            AccountParts.Categories | AccountParts.SubCategories, cancellationToken);

        if (account == null)
        {
            return ApplicationResult<CategoryOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12224),
                $"Account with ID '{accountId}' not found or user does not have access.")]);
        }

        var link = account.ActiveCategories().FirstOrDefault(x => x.CategoryId == categoryId);
        if (link is null)
        {
            return ApplicationResult<CategoryOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12225),
                $"Category with ID '{categoryId}' not found for account with ID '{accountId}'.")]);
        }

        return ApplicationResult<CategoryOutput?>.Success().SetData(link.ToCategoryOutput(account));
    }
}
