using Andor.Authorizations.Domain.Permissions;
using System.Net.Mime;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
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
public class AccountPaymentMethodController(IAccountPaymentMethodQueriesService service,
    IAccountCommandsService commandsService,
    ICurrentUserService currentUserService) : BaseController
{
    private readonly IAccountPaymentMethodQueriesService _service = service;

    [HttpPost("{accountId:guid}/payment-method")]
    [Authorize(Policy = AccountOperations.PaymentMethodsCreate)]
    [MapToApiVersion("1.0")]
    [Authorize]
    [ProducesResponseType(typeof(DefaultResponse<PaymentMethodOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(
        [FromRoute] Guid accountId,
        [FromBody] CreatePaymentMethodInput input,
        CancellationToken cancellationToken
    )
    {
        // The old body (typeId, no kind) still works: it creates a cash method.
        var kind = input.Kind == 0 ? PaymentMethodKind.Cash : (PaymentMethodKind)input.Kind;
        if (!Enum.IsDefined(kind))
        {
            return UnprocessableEntity();
        }

        var command = new CreateCustomPaymentMethodCommand(
            AccountId.Load(accountId),
            new Name(input.Name),
            string.IsNullOrWhiteSpace(input.Description) ? Description.Empty : new Description(input.Description),
            kind,
            CardOf(input.ClosingDay, input.DueDay, input.Limit, input.HolderUserId, input.Color, input.Last4),
            input.Color,
            currentUserService.GetCurrentUser(),
            cancellationToken);

        var output = await commandsService.CreateCustomPaymentMethodAsync(command);

        return Result(output);
    }

    /// <summary>Edits a payment method; the kind never changes. A template only takes the name; a locked one → 400 (16035).</summary>
    [HttpPut("{accountId:guid}/payment-method/{paymentMethodId:guid}")]
    [Authorize(Policy = AccountOperations.PaymentMethodsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PaymentMethodOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid accountId,
        [FromRoute] Guid paymentMethodId,
        [FromBody] UpdatePaymentMethodInput input,
        CancellationToken cancellationToken)
    {
        var command = new UpdatePaymentMethodCommand(AccountId.Load(accountId), PaymentMethodId.Load(paymentMethodId),
            new Name(input.Name),
            string.IsNullOrWhiteSpace(input.Description) ? Description.Empty : new Description(input.Description),
            CardOf(input.ClosingDay, input.DueDay, input.Limit, input.HolderUserId, input.Color, input.Last4), input.Color,
            currentUserService.GetCurrentUser(), cancellationToken);

        return Result(await commandsService.UpdatePaymentMethodAsync(command));
    }

    /// <summary>The months in which it is used; outside of them it is not offered for new movements.</summary>
    [HttpPut("{accountId:guid}/payment-method/{paymentMethodId:guid}/period")]
    [Authorize(Policy = AccountOperations.PaymentMethodsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PaymentMethodOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetPeriod(
        [FromRoute] Guid accountId,
        [FromRoute] Guid paymentMethodId,
        [FromBody] SetClassificationPeriodInput input,
        CancellationToken cancellationToken)
    {
        if (!PeriodInput.TryMonth(input.From, out var from) || !PeriodInput.TryMonth(input.To, out var to))
        {
            return Result(ApplicationResult<PaymentMethodOutput?>.Failure([AccountErrors.InvalidPeriod()]));
        }

        return Result(await commandsService.SetPaymentMethodPeriodAsync(new SetPaymentMethodPeriodCommand(AccountId.Load(accountId),
            PaymentMethodId.Load(paymentMethodId), from, to, currentUserService.GetCurrentUser(), cancellationToken)));
    }

    /// <summary>Hides (or shows again) the method in the pickers; history keeps it. "Pagamento de fatura" → 400.</summary>
    [HttpPatch("{accountId:guid}/payment-method/{paymentMethodId:guid}/active")]
    [Authorize(Policy = AccountOperations.PaymentMethodsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PaymentMethodOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetActive(
        [FromRoute] Guid accountId,
        [FromRoute] Guid paymentMethodId,
        [FromBody] SetPaymentMethodActiveInput input,
        CancellationToken cancellationToken)
        => Result(await commandsService.SetPaymentMethodActiveAsync(new SetPaymentMethodActiveCommand(AccountId.Load(accountId),
            PaymentMethodId.Load(paymentMethodId), input.IsActive, currentUserService.GetCurrentUser(), cancellationToken)));

    /// <summary>Template/locked → 400; used by movements → 400 (16034, inner message = count). Clears the subcategory suggestions.</summary>
    /// <summary>
    /// Refused while a movement uses it. The movements in the trash that use it cannot be restored afterwards: they are refused
    /// with their number (16215) until <paramref name="discardTrashed"/>, which deletes them for good.
    /// </summary>
    [HttpDelete("{accountId:guid}/payment-method/{paymentMethodId:guid}")]
    [Authorize(Policy = AccountOperations.PaymentMethodsDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete([FromRoute] Guid accountId, [FromRoute] Guid paymentMethodId,
        CancellationToken cancellationToken, [FromQuery] bool discardTrashed = false)
        => Result(await commandsService.DeletePaymentMethodAsync(new DeletePaymentMethodCommand(AccountId.Load(accountId),
            PaymentMethodId.Load(paymentMethodId), discardTrashed, currentUserService.GetCurrentUser(), cancellationToken)));

    private static CreditCardDetails? CardOf(int? closingDay, int? dueDay, decimal? limit, Guid? holderUserId, string? color, string? last4)
        => closingDay is null && dueDay is null && limit is null && holderUserId is null && string.IsNullOrWhiteSpace(last4)
            ? null
            : new CreditCardDetails(closingDay ?? 0, dueDay ?? 0, limit, holderUserId, color, last4);

    [HttpGet("{accountId:guid}/payment-method/{paymentMethodId:guid}")]
    [Authorize(Policy = AccountOperations.PaymentMethodsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PaymentMethodOutput?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetById(
        [FromRoute] Guid paymentMethodId,
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken
    )
    {
        var output = await _service.GetByAccountIdAndPaymentMethodIdAsync(accountId, paymentMethodId, cancellationToken);

        return Result(output);
    }

    [HttpGet("{accountId:guid}/payment-method")]
    [Authorize(Policy = AccountOperations.PaymentMethodsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ListPaymentMethodsOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        CancellationToken cancellationToken,
        [FromRoute] Guid accountId,
        [FromQuery] int? page = null,
        [FromQuery(Name = "per_page")] int? perPage = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sort = null,
        [FromQuery(Name = "type")] int? type = null,
        [FromQuery] SearchOrder? dir = null,
        [FromQuery(Name = "kind")] int? kind = null,
        [FromQuery(Name = "includeInactive")] bool includeInactive = false
    )
    {
        var input = new ListPaymentMethodsQuery();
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
        if (kind is not null)
            input.Kind = kind.Value;
        input.IncludeInactive = includeInactive;

        input.AccountId = accountId;

        input.Normalize();

        var output = await _service.GetByAccountIdAndPaymentMethodAsync(input, cancellationToken);

        return Result(output);
    }
}
