using System.Net.Mime;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Requests;
using Andor.Foundation.Contracts.Results;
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
public class AccountFinancialMovementsController(IAccountFinancialMovementsQueriesService service,
    IFinancialMovementCommandsService movements,
    IRecurringMovementsService recurrences,
    Andor.Accounts.Application.Ai.IAiDraftService aiDrafts,
    IPermissionService permissions,
    ICurrentUserService currentUserService) : BaseController
{
    private bool FromMobile => Request.IsFromMobile();

    /// <summary>The payments of a purchase paid with more than one method; null when the request has none.</summary>
    private static List<MovementPaymentRequest>? PaymentRequestsOf(List<MovementPaymentInput>? payments)
        => payments is { Count: > 0 }
            ? [.. payments.Select(p => new MovementPaymentRequest(PaymentMethodId.Load(p.PaymentMethodId), p.Value, InstallmentPurchaseOf(p.Installments),
                p.Invoice is { } invoice ? new InvoicePeriod.Invoice(invoice.Year, invoice.Month) : null))]
            : null;

    /// <summary>The installments of a request: the count, and the bank's dates and values when it states them.</summary>
    private static Andor.Accounts.Domain.Accounts.InstallmentPurchase? InstallmentPurchaseOf(MovementInstallmentsInput? input)
        => input is null
            ? null
            : new Andor.Accounts.Domain.Accounts.InstallmentPurchase(input.Count,
                input.Plan?.Select(r => new Andor.Accounts.Domain.Accounts.InstallmentPlanRow(r.Number, r.Date, r.Value,
                    r.Invoice is { } invoice ? new InvoicePeriod.Invoice(invoice.Year, invoice.Month) : null)).ToList(),
                input.Invoices?.GroupBy(i => i.Number).ToDictionary(g => g.Key, g => new InvoicePeriod.Invoice(g.Last().Year, g.Last().Month)));

    /// <summary>Whether the role of the caller in this budget also grants <paramref name="permission"/>.</summary>
    private async Task<bool> CanAsync(string permission, CancellationToken cancellationToken)
        => HttpContext.Items[AccountOperationHandler.AccessItemKey] is AccountAccess access &&
           (await permissions.GetPermissionsAsync(access.Role, cancellationToken)).Contains(permission);

    internal static MovementData DataOf(MovementFieldsInput input)
        => new(
            input.Date,
            string.IsNullOrWhiteSpace(input.Name) ? input.Description : input.Name,
            input.Description,
            input.Value,
            input.StatusId == 0 ? null : MovementStatus.GetByKey<MovementStatus>(input.StatusId),
            input.SubCategoryId is { } sub && sub != Guid.Empty ? SubCategoryId.Load(sub) : null,
            input.Lines is { Count: > 0 } lines
                ? lines.Select(l => new MovementLineData(SubCategoryId.Load(l.SubCategoryId), l.Value, l.Description)).ToList()
                : null,
            PaymentMethodId.Load(input.PaymentMethodId),
            input.Invoice is { } invoice ? new InvoicePeriod.Invoice(invoice.Year, invoice.Month) : null,
            input.InvoiceCardId is { } card ? PaymentMethodId.Load(card) : null,
            input.Installment is { } i ? new MovementInstallment(i.Number, i.Total, i.GroupId ?? Guid.NewGuid()) : null,
            input.RecurrenceId)
        {
            Type = TypeOf(input.Type),
            AutoRealize = input.AutoRealize,
            TransferKind = TransferKindOf(input.TransferKind),
            // an unknown kind goes on as an invalid one, so the domain refuses it instead of dropping the discount
            Discount = input.Discount is { } discount
                ? new MovementDiscount(discount.Value, MovementDiscount.KindOf(discount.Kind) ?? default, discount.ExpectedAt,
                    string.Equals(discount.Destination, "invoice", StringComparison.OrdinalIgnoreCase))
                : null,
            CardCredit = input.CardCredit is { } credit
                ? new CardCredit(Andor.Accounts.Domain.FinancialMovements.CardCredit.KindOf(credit.Kind) ?? default, credit.OriginalPurchaseId)
                : null,
            AssetId = input.AssetId is { } assetId && assetId != Guid.Empty ? assetId : null,
            AssetRole = input.AssetRole is { } assetRole && Enum.IsDefined(typeof(AssetMovementRole), assetRole)
                ? (AssetMovementRole)assetRole
                : null,
            GoalId = input.GoalId is { } goalId && goalId != Guid.Empty ? goalId : null,
        };

    /// <summary><c>?scope=</c> of an edit of an installment: <c>following</c>, <c>all</c>; anything else, only this one.</summary>
    private static InstallmentScope ScopeOf(string? scope) => scope?.ToLowerInvariant() switch
    {
        "following" => InstallmentScope.Following,
        "all" => InstallmentScope.All,
        _ => InstallmentScope.This,
    };

    /// <summary><c>?scope=following</c> on a delete: this one and the following; anything else, only this one.</summary>
    private static bool IsFollowing(string? scope) => string.Equals(scope, "following", StringComparison.OrdinalIgnoreCase);

    /// <summary>The <c>type</c> of the body; unknown or absent: derived from the subcategory or lines.</summary>
    internal static Andor.Accounts.Domain.MovementTypes.MovementType? TypeOf(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        "transfer" => Andor.Accounts.Domain.MovementTypes.MovementType.Transfer,
        "expense" => Andor.Accounts.Domain.MovementTypes.MovementType.MoneySpending,
        "income" => Andor.Accounts.Domain.MovementTypes.MovementType.MoneyDeposit,
        _ => null,
    };

    internal static TransferKind? TransferKindOf(string? kind) => kind?.Trim().ToLowerInvariant() switch
    {
        "card_cash_advance" => Andor.Accounts.Domain.FinancialMovements.TransferKind.CardCashAdvance,
        "investment_deposit" => Andor.Accounts.Domain.FinancialMovements.TransferKind.InvestmentDeposit,
        "investment_withdrawal" => Andor.Accounts.Domain.FinancialMovements.TransferKind.InvestmentWithdrawal,
        _ => null,
    };

    /// <summary>The name of the fee created with a card cash advance, in the language of the request.</summary>
    internal static string FeeName(string? acceptLanguage) => Andor.Accounts.Application.Queries.HistoryTexts.Language(acceptLanguage) switch
    {
        "en" => "Cash advance fee",
        "es" => "Comisión del retiro con tarjeta",
        _ => "Taxa do saque",
    };

    [HttpPost("{accountId:guid}/financial-movement")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RegisterFinancialMovement(
        [FromRoute] Guid accountId,
        [FromBody] RegisterFinancialMovementInput input,
        CancellationToken cancellationToken)
    {
        var command = new AddFinancialMovementCommand(AccountId.Load(accountId), DataOf(input), currentUserService.GetCurrentUser(),
            cancellationToken)
        {
            Origin = FromMobile ? MovementOrigin.Mobile : MovementOrigin.Manual,
            RepeatMonthly = input.RepeatMonthly == true,
            RepeatMonthlyDisabled = input.RepeatMonthly == false,
            Repeat = input.Repeat,
            FeeValue = input.Fee?.Value,
            FeeName = FeeName(Request.Headers.AcceptLanguage.ToString()),
            ParentMovementId = input.ParentMovementId is { } parent && parent != Guid.Empty ? FinancialMovementId.Load(parent) : null,
            Installments = InstallmentPurchaseOf(input.Installments),
            Payments = PaymentRequestsOf(input.Payments),
        };

        return Result(input.DraftId is { } draftId
            ? await aiDrafts.AddFromDraftAsync(command, draftId, DraftKindOf(input.DraftAttachmentKind))
            : await movements.AddAsync(command));
    }

    /// <summary>The <c>draftAttachmentKind</c> of the body; unknown or absent: what the document read suggests.</summary>
    private static AttachmentKind? DraftKindOf(string? kind) => kind?.Trim().ToLowerInvariant() switch
    {
        "invoice" => AttachmentKind.Invoice,
        "receipt" => AttachmentKind.Receipt,
        _ => null,
    };

    [HttpPut("{accountId:guid}/financial-movement/{id:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid accountId,
        [FromBody] ModifyFinancialMovementInput input,
        [FromRoute] Guid id,
        CancellationToken cancellationToken,
        [FromQuery] string? scope = null)
    {
        // removing the fee through the advance is still deleting a movement
        if (input.Fee is { Value: 0 } && !await CanAsync(AccountPermissions.Transactions.Delete, cancellationToken))
        {
            return Forbid();
        }

        return Result(await movements.EditAsync(new EditFinancialMovementCommand(AccountId.Load(accountId), FinancialMovementId.Load(id),
            DataOf(input), currentUserService.GetCurrentUser(), cancellationToken)
        {
            Mobile = FromMobile,
            RepeatMonthly = input.RepeatMonthly,
            Repeat = input.Repeat,
            ApplyToFuture = input.ApplyToFuture,
            Scope = ScopeOf(scope),
            Plan = input.Plan is { Count: > 0 } plan
                ? plan.Select(r => new Andor.Accounts.Domain.Accounts.InstallmentPlanRow(r.Number, r.Date, r.Value,
                    r.Invoice is { } invoice ? new InvoicePeriod.Invoice(invoice.Year, invoice.Month) : null)).ToList()
                : null,
            Installments = InstallmentPurchaseOf(input.Installments),
            Payments = PaymentRequestsOf(input.Payments),
            FeeValue = input.Fee?.Value,
            FeeName = FeeName(Request.Headers.AcceptLanguage.ToString()),
        }));
    }

    /// <summary>The movements of a payslip, from any of them: the incomes and then the deductions. Empty for any other movement.</summary>
    [HttpGet("{accountId:guid}/financial-movement/{id:guid}/payslip")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<FinancialMovementOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Payslip([FromRoute] Guid accountId, [FromRoute] Guid id, CancellationToken cancellationToken)
        => Result(await service.GetPayslipAsync(AccountId.Load(accountId), FinancialMovementId.Load(id), cancellationToken));

    /// <summary>Edits a payslip as one thing (day, status, repetition, incomes and deductions), all or nothing.</summary>
    [HttpPut("{accountId:guid}/financial-movement/{id:guid}/payslip")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdatePayslip([FromRoute] Guid accountId, [FromRoute] Guid id, [FromBody] ModifyPayslipInput input,
        CancellationToken cancellationToken)
    {
        // a line added or taken out is a movement created or deleted
        if ((input.RemovedIds.Count > 0 && !await CanAsync(AccountPermissions.Transactions.Delete, cancellationToken)) ||
            (input.Movements.Exists(m => m.Id is null) && !await CanAsync(AccountPermissions.Transactions.Create, cancellationToken)))
        {
            return Forbid();
        }

        return Result(await movements.EditPayslipAsync(new EditPayslipCommand(AccountId.Load(accountId), FinancialMovementId.Load(id), input.Date,
            input.StatusId == 0 ? null : MovementStatus.GetByKey<MovementStatus>(input.StatusId),
            input.Movements.Select(m => new PayslipMovementData(m.Id is { } line ? FinancialMovementId.Load(line) : null, m.Name, m.Description, m.Value,
                m.SubCategoryId is { } sub && sub != Guid.Empty ? SubCategoryId.Load(sub) : null,
                m.Lines is { Count: > 0 } lines
                    ? lines.Select(l => new MovementLineData(SubCategoryId.Load(l.SubCategoryId), l.Value, l.Description)).ToList()
                    : null,
                PaymentMethodId.Load(m.PaymentMethodId))).ToList(),
            input.RemovedIds.Select(FinancialMovementId.Load).ToList(), currentUserService.GetCurrentUser(), cancellationToken)
        {
            Mobile = FromMobile,
            RepeatMonthly = input.RepeatMonthly,
            AutoRealize = input.AutoRealize,
            ApplyToFuture = input.ApplyToFuture,
        }));
    }

    /// <summary>A change Larito proposed in the chat, applied when the person confirms it.</summary>
    [HttpPatch("{accountId:guid}/financial-movement/{id:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Patch(
        [FromRoute] Guid accountId,
        [FromBody] PatchFinancialMovementInput input,
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
        => Result(await movements.PatchAsync(new PatchFinancialMovementCommand(AccountId.Load(accountId), FinancialMovementId.Load(id),
            currentUserService.GetCurrentUser(), cancellationToken)
        {
            OriginDetail = FinancialMovementOriginDetails.LaritoChat,
            Name = string.IsNullOrWhiteSpace(input.Name) ? null : input.Name.Trim(),
            Description = input.Description,
            Value = input.Value,
            Date = input.Date,
            SubCategoryId = input.SubCategoryId is { } sub && sub != Guid.Empty ? SubCategoryId.Load(sub) : null,
            Scope = ScopeOf(input.Scope),
        }));

    /// <summary>Moves the movement to the trash (30 days, restorable).</summary>
    [HttpDelete("{accountId:guid}/financial-movement/{id:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete([FromRoute] Guid accountId, [FromRoute] Guid id, CancellationToken cancellationToken,
        [FromQuery] string? scope = null)
        => Result(await movements.DeleteAsync(new DeleteFinancialMovementCommand(AccountId.Load(accountId), FinancialMovementId.Load(id),
            currentUserService.GetCurrentUser(), cancellationToken) { Mobile = FromMobile, FollowingInstallments = IsFollowing(scope) }));

    /// <summary>Takes the movement out of the trash (within 30 days).</summary>
    [HttpPost("{accountId:guid}/financial-movement/{id:guid}/restore")]
    [Authorize(Policy = AccountOperations.TransactionsDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Restore([FromRoute] Guid accountId, [FromRoute] Guid id, CancellationToken cancellationToken)
        => Result(await movements.RestoreAsync(new RestoreFinancialMovementCommand(AccountId.Load(accountId), FinancialMovementId.Load(id),
            currentUserService.GetCurrentUser(), cancellationToken) { Mobile = FromMobile }));

    /// <summary>Restores the values before the latest edit (only that one, once). Notifies whoever had edited.</summary>
    [HttpPost("{accountId:guid}/financial-movement/{id:guid}/history/{eventId:guid}/revert")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Revert([FromRoute] Guid accountId, [FromRoute] Guid id, [FromRoute] Guid eventId,
        CancellationToken cancellationToken)
        => Result(await movements.RevertEditAsync(new RevertFinancialMovementEditCommand(AccountId.Load(accountId),
            FinancialMovementId.Load(id), eventId, currentUserService.GetCurrentUser(), cancellationToken)));

    [HttpGet("{accountId:guid}/recurring-movement/{recurrenceId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<RecurringMovementOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRecurringMovement([FromRoute] Guid accountId, [FromRoute] Guid recurrenceId,
        CancellationToken cancellationToken)
        => Result(await recurrences.GetAsync(AccountId.Load(accountId), recurrenceId, cancellationToken));

    /// <summary>Stops repeating from this month and removes the future planned movements nobody edited.</summary>
    [HttpDelete("{accountId:guid}/recurring-movement/{recurrenceId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<RecurringMovementOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> StopRecurringMovement([FromRoute] Guid accountId, [FromRoute] Guid recurrenceId,
        CancellationToken cancellationToken)
        => Result(await recurrences.StopAsync(AccountId.Load(accountId), recurrenceId, currentUserService.GetCurrentUser(),
            cancellationToken));

    /// <summary>Autocomplete of the name: up to 5 names of the last 12 months, each with its latest movement as template.</summary>
    [HttpGet("{accountId:guid}/financial-movement/name-suggestions")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<NameSuggestionOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> NameSuggestions([FromRoute] Guid accountId, [FromQuery] string? q, CancellationToken cancellationToken)
        => Result(await service.NameSuggestionsAsync(AccountId.Load(accountId), q, cancellationToken));

    [HttpGet("{accountId:guid}/financial-movement/{financialMovementId:guid}/history")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<MovementHistoryEventOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> History([FromRoute] Guid accountId, [FromRoute] Guid financialMovementId,
        CancellationToken cancellationToken)
    {
        var canEdit = await CanAsync(AccountPermissions.Transactions.Edit, cancellationToken);

        return Result(await service.GetHistoryAsync(AccountId.Load(accountId), FinancialMovementId.Load(financialMovementId), canEdit,
            cancellationToken));
    }

    /// <summary>The whole series of an installment; empty for any other movement.</summary>
    [HttpGet("{accountId:guid}/financial-movement/{financialMovementId:guid}/installments")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<InstallmentSeriesRowOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> InstallmentSeries([FromRoute] Guid accountId, [FromRoute] Guid financialMovementId,
        CancellationToken cancellationToken)
        => Result(await service.GetInstallmentSeriesAsync(AccountId.Load(accountId), FinancialMovementId.Load(financialMovementId),
            cancellationToken));

    /// <summary>The invoices of a card that were already paid.</summary>
    [HttpGet("{accountId:guid}/financial-movement/paid-invoices")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<MovementInvoiceOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PaidInvoices([FromRoute] Guid accountId, [FromQuery] Guid cardId, CancellationToken cancellationToken)
        => Result(await service.GetPaidInvoicesAsync(AccountId.Load(accountId), PaymentMethodId.Load(cardId), cancellationToken));

    [HttpGet("{accountId:guid}/financial-movement/{financialMovementId:guid}/invoice-purchases")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<InvoicePurchaseOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> InvoicePurchases([FromRoute] Guid accountId, [FromRoute] Guid financialMovementId,
        CancellationToken cancellationToken)
        => Result(await service.GetInvoicePurchasesAsync(AccountId.Load(accountId), FinancialMovementId.Load(financialMovementId),
            cancellationToken));

    [HttpGet("{accountId:guid}/financial-movement/{financialMovementId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetById([FromRoute] Guid accountId, [FromRoute] Guid financialMovementId,
        CancellationToken cancellationToken)
        => Result(await service.GetByAccountIdAndFinancialMovementIdAsync(accountId, financialMovementId, cancellationToken));

    /// <summary>
    /// The month's movements with filters (<c>memberId</c>, <c>payment</c>, <c>status</c>, <c>type</c>, <c>audit</c>, <c>search</c> on
    /// name + description, <c>category</c>, <c>subCategory</c> (also by split lines), <c>card</c>, <c>dateFrom</c>/<c>dateTo</c> (days of the month), <c>minValue</c>/<c>maxValue</c>) and the <c>summary</c>.
    /// <c>card</c> + <c>invoice=YYYY-MM</c> lists the purchases of that card invoice, whatever their date ("Ver fatura").
    /// </summary>
    [HttpGet("{accountId:guid}/financial-movement")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ListFinancialMovementsOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken,
        [FromQuery] int? page = null,
        [FromQuery(Name = "per_page")] int? perPage = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sort = null,
        [FromQuery] SearchOrder? dir = null,
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        [FromQuery] Guid? memberId = null,
        [FromQuery] string? payment = null,
        [FromQuery] string? status = null,
        [FromQuery] string? audit = null,
        [FromQuery] Guid? category = null,
        [FromQuery] Guid? subCategory = null,
        [FromQuery] Guid? card = null,
        [FromQuery] string? invoice = null,
        [FromQuery] string? type = null,
        [FromQuery] DateOnly? dateFrom = null,
        [FromQuery] DateOnly? dateTo = null,
        [FromQuery] decimal? minValue = null,
        [FromQuery] decimal? maxValue = null)
    {
        var input = new ListFinancialMovementsQuery();
        if (page is not null)
            input.Page = page.Value;
        if (perPage is not null)
            input.PerPage = perPage.Value;
        if (!string.IsNullOrWhiteSpace(search))
            input.Search = search;
        if (!string.IsNullOrWhiteSpace(sort))
            input.OrderBy = sort;
        input.Order = dir is null ? Andor.Foundation.Application.Queries.SearchOrder.Desc : (Andor.Foundation.Application.Queries.SearchOrder)dir.Value;

        input.Year = year ?? DateTime.UtcNow.Year;
        input.Month = month ?? DateTime.UtcNow.Month;
        input.AccountId = accountId;
        input.MemberId = memberId;
        input.Payment = payment;
        input.Status = status;
        input.Type = type?.Trim().ToLowerInvariant();
        input.Audit = audit;
        input.CategoryId = category;
        input.SubCategoryId = subCategory;
        input.CardId = card;
        input.DateFrom = dateFrom;
        input.DateTo = dateTo;
        input.MinValue = minValue;
        input.MaxValue = maxValue;
        if (invoice is { Length: 7 } && int.TryParse(invoice[..4], out var invoiceYear) && int.TryParse(invoice[5..], out var invoiceMonth))
        {
            input.InvoiceYear = invoiceYear;
            input.InvoiceMonth = invoiceMonth;
        }

        if (input.PerPage <= 0)
            input.PerPage = 500;

        return Result(await service.GetByAccountIdAndFinancialMovementAsync(input, cancellationToken));
    }
}
