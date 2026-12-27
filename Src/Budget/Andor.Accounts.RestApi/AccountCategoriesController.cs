using Andor.Accounts.Contracts.Accounts.Requests;
using Andor.Authorizations.Domain.Permissions;
using System.Net.Mime;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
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
public class AccountCategoriesController(IAccountCategoriesQueriesService service,
    IAccountCommandsService commandsService,
    ICurrentUserService currentUserService) : BaseController
{
    private readonly IAccountCategoriesQueriesService _service = service;

    [HttpPost("{accountId:guid}/category")]
    [Authorize(Policy = AccountOperations.CategoriesCreate)]
    [MapToApiVersion("1.0")]
    [Authorize]
    [ProducesResponseType(typeof(DefaultResponse<CategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(
        [FromRoute] Guid accountId,
        [FromBody] CreateCategoryInput input,
        CancellationToken cancellationToken
    )
    {
        MovementType type;
        try
        {
            type = MovementType.GetByKey<MovementType>(input.TypeId);
        }
        catch (InvalidOperationException)
        {
            return UnprocessableEntity();
        }

        if (!type.IsCategoryType)
        {
            return UnprocessableEntity();
        }

        var command = new CreateCustomCategoryCommand(
            AccountId.Load(accountId),
            new Name(input.Name),
            string.IsNullOrWhiteSpace(input.Description) ? Description.Empty : new Description(input.Description),
            type,
            currentUserService.GetCurrentUser(),
            cancellationToken)
        {
            Avatar = input.Avatar,
            Color = input.Color,
        };

        var output = await commandsService.CreateCustomCategoryAsync(command);

        return Result(output);
    }

    /// <summary>The months in which it is used; outside of them it is not offered for new movements.</summary>
    [HttpPut("{accountId:guid}/category/{categoryId:guid}/period")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<CategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetPeriod(
        [FromRoute] Guid accountId,
        [FromRoute] Guid categoryId,
        [FromBody] SetClassificationPeriodInput input,
        CancellationToken cancellationToken)
    {
        if (!PeriodInput.TryMonth(input.From, out var from) || !PeriodInput.TryMonth(input.To, out var to))
        {
            return Result(ApplicationResult<CategoryOutput?>.Failure([AccountErrors.InvalidPeriod()]));
        }

        return Result(await commandsService.SetCategoryPeriodAsync(new SetCategoryPeriodCommand(AccountId.Load(accountId),
            CategoryId.Load(categoryId), from, to, currentUserService.GetCurrentUser(), cancellationToken)));
    }

    /// <summary>Hides (or shows again) the category in the pickers of this account; history keeps it.</summary>
    [HttpPatch("{accountId:guid}/category/{categoryId:guid}/active")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<CategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetActive(
        [FromRoute] Guid accountId,
        [FromRoute] Guid categoryId,
        [FromBody] SetClassificationActiveInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.SetCategoryActiveAsync(new SetCategoryActiveCommand(AccountId.Load(accountId),
            CategoryId.Load(categoryId), input.IsActive, currentUserService.GetCurrentUser(), cancellationToken)));

    /// <summary>Renames / re-icons a category. A template gets the values as overrides for this account. The type never changes.</summary>
    /// <summary>Saves the order in which they show.</summary>
    [HttpPut("{accountId:guid}/category/order")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Reorder(
        [FromRoute] Guid accountId,
        [FromBody] ClassificationOrderInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.ReorderAsync(new ReorderClassificationCommand(AccountId.Load(accountId), false, input.Ids ?? [],
            currentUserService.GetCurrentUser(), cancellationToken)));

    [HttpPut("{accountId:guid}/category/{categoryId:guid}")]
    [Authorize(Policy = AccountOperations.CategoriesEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<CategoryOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid accountId,
        [FromRoute] Guid categoryId,
        [FromBody] UpdateCategoryInput input,
        CancellationToken cancellationToken)
    {
        var command = new UpdateCategoryCommand(AccountId.Load(accountId), CategoryId.Load(categoryId), new Name(input.Name),
            string.IsNullOrWhiteSpace(input.Description) ? Description.Empty : new Description(input.Description), input.Avatar, input.Color,
            currentUserService.GetCurrentUser(), cancellationToken);

        return Result(await commandsService.UpdateCategoryAsync(command));
    }

    /// <summary>Deletes a custom category and its subcategories. Template → 400 (16033); with movements → 400 (16034, inner message = count).</summary>
    /// <summary>
    /// Refused while a movement uses it. The movements in the trash that use it cannot be restored afterwards: they are refused
    /// with their number (16215) until <paramref name="discardTrashed"/>, which deletes them for good.
    /// </summary>
    [HttpDelete("{accountId:guid}/category/{categoryId:guid}")]
    [Authorize(Policy = AccountOperations.CategoriesDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete([FromRoute] Guid accountId, [FromRoute] Guid categoryId,
        CancellationToken cancellationToken, [FromQuery] bool discardTrashed = false)
        => Result(await commandsService.DeleteCategoryAsync(new DeleteCategoryCommand(AccountId.Load(accountId),
            CategoryId.Load(categoryId), discardTrashed, currentUserService.GetCurrentUser(), cancellationToken)));

    [HttpGet("{accountId:guid}/category/{categoryId:guid}")]
    [Authorize(Policy = AccountOperations.CategoriesView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<CategoryOutput?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetById(
        [FromRoute] Guid accountId,
        [FromRoute] Guid categoryId,
        CancellationToken cancellationToken
    )
    {
        var output = await _service.GetByAccountIdAndCategoryIdAsync(accountId, categoryId, cancellationToken);

        return Result(output);
    }

    [HttpGet("{accountId:guid}/category")]
    [Authorize(Policy = AccountOperations.CategoriesView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ListCategoriesOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        CancellationToken cancellationToken,
        [FromRoute(Name = "accountId")] Guid accountId,
        [FromQuery] int? page = null,
        [FromQuery(Name = "per_page")] int? perPage = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sort = null,
        [FromQuery] SearchOrder? dir = null,
        [FromQuery(Name = "type")] int? type = null,
        [FromQuery(Name = "includeInactive")] bool includeInactive = false
    )
    {
        var input = new ListCategoriesQuery();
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
        if (type is not null)
            input.Type = type.Value;

        input.IncludeInactive = includeInactive;
        input.AccountId = accountId;

        input.Normalize();

        var output = await _service.GetByAccountIdAndCategoryAsync(input, cancellationToken);

        return Result(output);
    }
}
