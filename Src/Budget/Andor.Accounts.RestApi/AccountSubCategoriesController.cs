using Andor.Authorizations.Domain.Permissions;
using Andor.Accounts.Contracts.Accounts.Requests;
using System.Net.Mime;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.SubCategories;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Requests;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/account")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public class AccountSubCategoriesController(IAccountSubCategoriesQueriesService service,
    IAccountCommandsService commandsService,
    ICurrentUserService currentUserService) : BaseController
{
    private readonly IAccountSubCategoriesQueriesService _service = service;

    [HttpPost("{accountId:guid}/sub-category")]
    [Authorize(Policy = AccountOperations.CategoriesCreate)]
    [MapToApiVersion("1.0")]
    [Authorize]
    [ProducesResponseType(typeof(DefaultResponse<SubCategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create(
        [FromRoute] Guid accountId,
        [FromBody] CreateSubCategoryInput input,
        CancellationToken cancellationToken
    )
    {
        var command = new CreateCustomSubCategoryCommand(
            AccountId.Load(accountId),
            new Name(input.Name),
            string.IsNullOrWhiteSpace(input.Description) ? Description.Empty : new Description(input.Description),
            CategoryId.Load(input.CategoryId),
            input.DefaultPaymentMethodId.HasValue ? PaymentMethodId.Load(input.DefaultPaymentMethodId.Value) : null,
            currentUserService.GetCurrentUser(),
            cancellationToken);

        var output = await commandsService.CreateCustomSubCategoryAsync(command);

        return Result(output);
    }

    /// <summary>The months in which it is used; outside of them it is not offered for new movements.</summary>
    [HttpPut("{accountId:guid}/sub-category/{subCategoryId:guid}/period")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<SubCategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetPeriod(
        [FromRoute] Guid accountId,
        [FromRoute] Guid subCategoryId,
        [FromBody] SetClassificationPeriodInput input,
        CancellationToken cancellationToken)
    {
        if (!PeriodInput.TryMonth(input.From, out var from) || !PeriodInput.TryMonth(input.To, out var to))
        {
            return Result(ApplicationResult<SubCategoryOutput?>.Failure([AccountErrors.InvalidPeriod()]));
        }

        return Result(await commandsService.SetSubCategoryPeriodAsync(new SetSubCategoryPeriodCommand(AccountId.Load(accountId),
            SubCategoryId.Load(subCategoryId), from, to, currentUserService.GetCurrentUser(), cancellationToken)));
    }

    /// <summary>Hides (or shows again) the subcategory in the pickers of this account; history keeps it.</summary>
    [HttpPatch("{accountId:guid}/sub-category/{subCategoryId:guid}/active")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<SubCategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetActive(
        [FromRoute] Guid accountId,
        [FromRoute] Guid subCategoryId,
        [FromBody] SetClassificationActiveInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.SetSubCategoryActiveAsync(new SetSubCategoryActiveCommand(AccountId.Load(accountId),
            SubCategoryId.Load(subCategoryId), input.IsActive, currentUserService.GetCurrentUser(), cancellationToken)));

    /// <summary>Edits a subcategory (a custom one may move to another category of the same type with room).</summary>
    /// <summary>Saves the order in which they show.</summary>
    [HttpPut("{accountId:guid}/sub-category/order")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Reorder(
        [FromRoute] Guid accountId,
        [FromBody] ClassificationOrderInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.ReorderAsync(new ReorderClassificationCommand(AccountId.Load(accountId), true, input.Ids ?? [],
            currentUserService.GetCurrentUser(), cancellationToken)));

    [HttpPut("{accountId:guid}/sub-category/{subCategoryId:guid}")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<SubCategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid accountId,
        [FromRoute] Guid subCategoryId,
        [FromBody] UpdateSubCategoryInput input,
        CancellationToken cancellationToken)
    {
        var command = new UpdateSubCategoryCommand(AccountId.Load(accountId),
            Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId.Load(subCategoryId), new Name(input.Name),
            string.IsNullOrWhiteSpace(input.Description) ? Description.Empty : new Description(input.Description),
            CategoryId.Load(input.CategoryId),
            input.DefaultPaymentMethodId.HasValue ? PaymentMethodId.Load(input.DefaultPaymentMethodId.Value) : null,
            currentUserService.GetCurrentUser(), cancellationToken);

        return Result(await commandsService.UpdateSubCategoryAsync(command));
    }

    /// <summary>
    /// Refused while a movement uses it. The movements in the trash that use it cannot be restored afterwards: they are refused
    /// with their number (16215) until <paramref name="discardTrashed"/>, which deletes them for good.
    /// </summary>
    [HttpDelete("{accountId:guid}/sub-category/{subCategoryId:guid}")]
    [Authorize(Policy = AccountOperations.CategoriesDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete([FromRoute] Guid accountId, [FromRoute] Guid subCategoryId,
        CancellationToken cancellationToken, [FromQuery] bool discardTrashed = false)
        => Result(await commandsService.DeleteSubCategoryAsync(new DeleteSubCategoryCommand(AccountId.Load(accountId),
            Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId.Load(subCategoryId), discardTrashed, currentUserService.GetCurrentUser(), cancellationToken)));

    [HttpGet("{accountId:guid}/sub-category/{subCategoryId:guid}")]
    [Authorize(Policy = AccountOperations.CategoriesView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<SubCategoryOutput?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetById(
        [FromRoute] Guid accountId,
        [FromRoute] Guid subCategoryId,
        CancellationToken cancellationToken
    )
    {
        var output = await _service.GetByAccountIdAndSubCategoryIdAsync(accountId, subCategoryId, cancellationToken);

        return Result(output);
    }

    [HttpGet("{accountId:guid}/sub-category")]
    [Authorize(Policy = AccountOperations.CategoriesView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ListSubCategoriesOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken,
        [FromQuery] int? page = null,
        [FromQuery(Name = "per_page")] int? perPage = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sort = null,
        [FromQuery] SearchOrder? dir = null,
        [FromQuery(Name = "category")] Guid? category = null,
        [FromQuery(Name = "includeInactive")] bool includeInactive = false
    )
    {
        var input = new ListSubCategoriesQuery();
        if (page is not null)
            input.Page = page.Value;
        if (perPage is not null)
            input.PerPage = perPage.Value;
        if (!string.IsNullOrWhiteSpace(search))
            input.Search = search;
        if (!string.IsNullOrWhiteSpace(sort))
            input.OrderBy = sort;
        if (dir is not null)
            input.Order = (Andor.Foundation.Application.Queries.SearchOrder)dir.Value;
        if (category is not null)
            input.CategoryId = (CategoryId)category.Value;
        input.IncludeInactive = includeInactive;
        input.AccountId = accountId;

        input.Normalize();

        var output = await _service.GetByAccountIdAndSubCategoryAsync(input, cancellationToken);

        return Result(output);
    }
}
