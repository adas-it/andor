using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Queries;

/// <summary>Subcategories with effective name and suggested payment method. No items = empty list.</summary>
public class AccountSubCategoriesQueriesService(IAccountQueriesRepository accountQueriesRepository,
    ICurrentUserService currentUserService) : IAccountSubCategoriesQueriesService
{
    public async Task<ApplicationResult<ListSubCategoriesOutput?>> GetByAccountIdAndSubCategoryAsync(ListSubCategoriesQuery query, CancellationToken cancellationToken)
    {
        var user = currentUserService.GetCurrentUser();
        var account = await accountQueriesRepository.GetPartialForMemberAsync(query.AccountId, user.UserId,
            AccountParts.Classification, cancellationToken);

        if (account == null)
        {
            return ApplicationResult<ListSubCategoriesOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12222),
                $"Account with ID '{query.AccountId}' not found or user does not have access.")]);
        }

        var items = account.ActiveSubCategories()
            .Where(x => account.ActiveCategories().Any(c => c.CategoryId == x.RequiredSubCategory.CategoryId
                && (query.IncludeInactive || c.IsActive)))
            .Where(x => query.IncludeInactive || x.IsActive)
            .Select(x => x.ToSubCategoryOutput(account))
            .Where(x => x.Name.Contains(query.Search ?? string.Empty, StringComparison.OrdinalIgnoreCase));

        if (query.CategoryId.HasValue)
        {
            items = items.Where(x => x.Category.Id == query.CategoryId.Value.ToString());
        }

        items = query.Order == SearchOrder.Desc
            ? items.OrderByDescending(x => x.Name)
            : items.OrderBy(x => x.Order ?? int.MaxValue).ThenBy(x => x.Name);

        var subCategories = items.ToList();
        var output = new ListSubCategoriesOutput(query.Page, query.PerPage, subCategories.Count,
            subCategories.Skip(query.Page * query.PerPage).Take(query.PerPage).ToList());

        return ApplicationResult<ListSubCategoriesOutput?>.Success().SetData(output);
    }

    public async Task<ApplicationResult<SubCategoryOutput?>> GetByAccountIdAndSubCategoryIdAsync(AccountId accountId, SubCategoryId subCategoryId, CancellationToken cancellationToken)
    {
        var user = currentUserService.GetCurrentUser();
        var account = await accountQueriesRepository.GetPartialForMemberAsync(accountId, user.UserId,
            AccountParts.Classification, cancellationToken);

        if (account == null)
        {
            return ApplicationResult<SubCategoryOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12222),
                $"Account with ID '{accountId}' not found or user does not have access.")]);
        }

        var link = account.ActiveSubCategories().FirstOrDefault(x => x.SubCategoryId == subCategoryId);
        if (link is null)
        {
            return ApplicationResult<SubCategoryOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12223),
                $"Sub-category with ID '{subCategoryId}' not found for account with ID '{accountId}'.")]);
        }

        return ApplicationResult<SubCategoryOutput?>.Success().SetData(link.ToSubCategoryOutput(account));
    }
}
