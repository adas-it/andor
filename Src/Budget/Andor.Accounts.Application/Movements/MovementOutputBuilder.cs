using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovementStatuses;
using Andor.Accounts.Contracts.MovementTypes;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Application.Movements;

/// <summary>Builds the list items (spec "Lista de Movimentos" §3.3) with members' names and the account's effective names.</summary>
public interface IMovementOutputBuilder
{
    Task<List<FinancialMovementOutput>> BuildAsync(Account account, IReadOnlyList<FinancialMovement> movements,
        IReadOnlyDictionary<Guid, List<MovementAttachmentOutput>>? attachments, CancellationToken cancellationToken);
}

public class MovementOutputBuilder(IMemberProfileRepository members,
    Domain.FinancialMovements.Repositories.IFinancialMovementQueriesRepository queries,
    IRecurringMovementQueries recurrences) : IMovementOutputBuilder
{
    /// <summary>The <c>kind</c> of a movement: <c>transfer</c> (neither income nor expense), <c>income</c> or <c>expense</c>.</summary>
    public static string KindCode(MovementType type)
    {
        if (type == MovementType.Transfer)
        {
            return "transfer";
        }

        return type == MovementType.MoneyDeposit ? "income" : "expense";
    }

    /// <summary>A card cash advance with its live fee, or the fee of one; null otherwise.</summary>
    public static MovementTransferOutput? TransferOf(FinancialMovement m, IReadOnlyDictionary<Guid, Guid> fees)
    {
        if (m.TransferKind is { } kind)
        {
            return new MovementTransferOutput(MovementState.TransferKindCode(kind),
                fees.TryGetValue(m.Id.Value, out var fee) ? fee.ToString() : null, null)
            {
                RepaidInInstallments = m.IsRepaidInInstallments,
            };
        }

        return m.ParentMovementId is { } parent && m.IsAdvanceFee
            ? new MovementTransferOutput(MovementState.TransferKindCode(TransferKind.CardCashAdvance), null, parent.Value.ToString())
            : null;
    }

    public static string OriginCode(MovementOrigin origin) => origin switch
    {
        MovementOrigin.Mobile => "mobile",
        MovementOrigin.Recurrence => "recurrence",
        MovementOrigin.SpreadsheetImport => "spreadsheet_import",
        MovementOrigin.PdfImportAi => "pdf_import_ai",
        MovementOrigin.System => "system",
        _ => "manual",
    };

    public static MovementMemberOutput? Member(Guid? userId, IReadOnlyDictionary<Guid, MemberProfile> profiles)
    {
        if (userId is not { } id || id == Guid.Empty)
        {
            return null;
        }

        var profile = profiles.GetValueOrDefault(id);
        var name = profile?.Name ?? MemberProfile.Unknown;
        return new MovementMemberOutput(id.ToString(), name, profile?.Initials ?? MemberProfile.InitialsOf(name));
    }

    public async Task<List<FinancialMovementOutput>> BuildAsync(Account account, IReadOnlyList<FinancialMovement> movements,
        IReadOnlyDictionary<Guid, List<MovementAttachmentOutput>>? attachments, CancellationToken cancellationToken)
    {
        var ids = movements.SelectMany(m => new[] { m.CreatedByUserId, m.UpdatedByUserId ?? Guid.Empty, m.DeletedByUserId ?? Guid.Empty })
            .Where(x => x != Guid.Empty).Distinct().ToList();
        var profiles = await members.GetManyAsync(ids, cancellationToken);
        // the fees are read only when there are card cash advances in the list
        var advances = movements.Where(m => m.IsCardCashAdvance).Select(m => m.Id.Value).ToList();
        IReadOnlyDictionary<Guid, Guid> fees = advances.Count == 0
            ? new Dictionary<Guid, Guid>()
            : await queries.LiveChildrenAsync(advances, cancellationToken);
        var credits = await queries.CashbackCreditsAsync(movements.Where(m => m.Cashback is not null).Select(m => m.Id.Value).ToList(),
            cancellationToken);
        var splits = await queries.SplitPaymentsAsync(movements.Where(m => m.IsMultiPayment)
            .Select(m => m.ParentMovementId?.Value ?? m.Id.Value).Distinct().ToList(), cancellationToken);
        var installments = await queries.InstallmentTotalsAsync(
            movements.Select(m => m.InstallmentGroupId).OfType<Guid>().Distinct().ToList(), cancellationToken);
        var recurrenceIds = movements.Select(m => m.RecurrenceId).OfType<Guid>().Distinct().ToList();
        var recurrenceMap = await recurrences.GetManyAsync(account.Id, recurrenceIds, cancellationToken);
        return movements.Select(m =>
        {
            var output = Map(account, m, profiles, attachments?.GetValueOrDefault(m.Id.Value), fees);
            output.Discount = DiscountOf(m, credits);
            output.Installment = InstallmentOf(m, installments);
            if (m.RecurrenceId is { } recId && recurrenceMap.TryGetValue(recId, out var recurrence))
            {
                output.Repeat = RecurringMovementsService.RepeatOutput(recurrence, m.EffectiveRecurrenceDate);
            }
            if (m is { IsMultiPayment: true, IsExtraPayment: false } && splits.GetValueOrDefault(m.Id.Value) is { Count: > 1 } payments)
            {
                output.Payments = payments.Select(p => new MovementPaymentOutput(p.PaymentMethodId.ToString(),
                    account.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId.Value == p.PaymentMethodId)?.RequiredPaymentMethod.Name.Value ?? string.Empty,
                    p.Value, p.Installments)).ToList();
                output.Value = payments.Sum(p => p.Value);
            }

            output.Payslip = m.PayslipId is { } payslip ? new MovementPayslipOutput(payslip.ToString()) : null;
            output.AdvanceRepayment = m is { PrincipalValue: { } principal, ParentMovementId: { } advance }
                ? new MovementAdvanceRepaymentOutput(advance.Value.ToString(), principal)
                : null;
            output.CashbackOf = m.IsCashbackCredit ? m.ParentMovementId?.Value.ToString() : null;
            output.CardCredit = m.CardCredit is { } credit
                ? new MovementCardCreditOutput(CardCredit.CodeOf(credit.Kind), credit.OriginalPurchaseId?.ToString(), m.OffsetsExpense)
                : null;
            output.AssetId = m.AssetId;
            output.AssetRole = m.AssetRole is { } role ? (int)role : null;
            output.GoalId = m.GoalId;
            output.PlanningTaskId = m.PlanningTaskId;
            return output;
        }).ToList();
    }

    private static MovementInstallmentOutput? InstallmentOf(FinancialMovement m, IReadOnlyDictionary<Guid, decimal> totals)
        => m.Installment is { } i
            ? new MovementInstallmentOutput(i.Number, i.Total, i.GroupId.ToString(),
                totals.TryGetValue(i.GroupId, out var total) ? total : null)
            : null;

    private static MovementDiscountOutput? DiscountOf(FinancialMovement m, IReadOnlyDictionary<Guid, CashbackCreditState> credits)
    {
        if (m.Discount is not { } discount)
        {
            return null;
        }

        var output = new MovementDiscountOutput(discount.Value, MovementDiscount.CodeOf(discount.Kind), discount.ExpectedAt)
        {
            Destination = discount.OnInvoice ? "invoice" : null,
        };
        if (m.Cashback is null)
        {
            return output;
        }

        var credit = credits.GetValueOrDefault(m.Id.Value);
        return output with { Status = credit is { Received: true } ? "received" : "planned", CreditMovementId = credit?.Id.ToString() };
    }

    private static string NameOfSub(Account account, Andor.Accounts.Domain.SubCategories.SubCategory s)
        => account.SubCategories.FirstOrDefault(x => x.SubCategoryId == s.Id)?.EffectiveName ?? s.Name?.Value ?? string.Empty;

    private static MovementCategoryOutput? CategoryOf(Account account, Andor.Accounts.Domain.SubCategories.SubCategory s)
    {
        var link = account.Categories.FirstOrDefault(x => x.CategoryId == s.CategoryId);
        var category = link?.Category ?? s.Category;
        return category is null
            ? null
            : new MovementCategoryOutput(category.Id.ToString(), link?.EffectiveName ?? category.Name?.Value ?? string.Empty,
                link?.EffectiveAvatar ?? category.Avatar, link?.EffectiveColor ?? category.Color);
    }

    private static MovementSplitOutput SplitOf(Account account, FinancialMovement m)
    {
        var lines = m.Lines.OrderBy(x => x.Order).ToList();
        return new MovementSplitOutput(lines.Count, lines.Select(l =>
        {
            var category = CategoryOf(account, l.SubCategory);
            return new MovementSplitLineOutput(l.SubCategoryId.ToString(), NameOfSub(account, l.SubCategory), category?.Id ?? string.Empty,
                category?.Name ?? string.Empty, l.Value, l.Description);
        }).ToList());
    }

    /// <summary>The category of the movement; of a split, only when every line has the same one.</summary>
    private static MovementCategoryOutput? CommonCategoryOf(Account account, FinancialMovement m)
    {
        if (!m.IsSplit)
        {
            return m.SubCategory is { } sub ? CategoryOf(account, sub) : null;
        }

        var lines = m.Lines.OrderBy(x => x.Order).ToList();
        return lines.Select(l => l.SubCategory.CategoryId).Distinct().Count() == 1 ? CategoryOf(account, lines[0].SubCategory) : null;
    }

    private static MovementInvoiceOutput? InvoiceOf(FinancialMovement m)
    {
        if (m.InvoiceYear is not { } year || m.InvoiceMonth is not { } month)
        {
            return null;
        }

        var cardId = m.IsInvoicePayment ? m.InvoiceCardId?.ToString() : m.PaymentMethodId.ToString();
        return cardId is null ? null : new MovementInvoiceOutput(cardId, year, month);
    }

    private static FinancialMovementOutput Map(Account account, FinancialMovement m, IReadOnlyDictionary<Guid, MemberProfile> profiles,
        List<MovementAttachmentOutput>? attachments, IReadOnlyDictionary<Guid, Guid> fees)
    {
        var pmLink = account.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == m.PaymentMethodId);
        var paymentMethod = pmLink is not null
            ? pmLink.ToPaymentMethodOutput(account)
            : m.PaymentMethod.ToPaymentMethodOutput(null)!;

        var split = m.IsSplit ? SplitOf(account, m) : null;
        var commonCategory = CommonCategoryOf(account, m);
        var invoice = InvoiceOf(m);

        var subOutput = m.SubCategory is { } s
            ? account.SubCategories.FirstOrDefault(x => x.SubCategoryId == s.Id)?.ToSubCategoryOutput(account) ?? s.ToSubCategoryOutput(0)
            : null;

        return new FinancialMovementOutput
        {
            Id = m.Id.Value,
            Date = m.Date,
            Name = m.Name,
            Description = m.Description,
            Value = m.Value,
            SubCategory = subOutput,
            Type = new MovementTypeOutput(m.Type.Key, m.Type.Name),
            Kind = KindCode(m.Type),
            Transfer = TransferOf(m, fees),
            Status = new FinancialMovementStatusOutput(m.Status.Key, m.Status.Name),
            StatusCode = m.Status == MovementStatus.Accomplished ? "realized" : "planned",
            PaymentMethod = paymentMethod,
            Category = commonCategory,
            Split = split,
            Invoice = invoice,
            IsInvoicePayment = m.IsInvoicePayment,
            GrossValue = m.GrossValue,
            IsRecurring = m.RecurrenceId.HasValue,
            AutoRealize = m.AutoRealize,
            Origin = OriginCode(m.Origin),
            OriginDetail = m.OriginDetail,
            Attachments = attachments ?? [],
            CreatedBy = Member(m.CreatedByUserId, profiles),
            CreatedAt = m.CreatedAt,
            LastEditedBy = Member(m.UpdatedByUserId, profiles),
            LastEditedAt = m.UpdatedAt,
            EditedByOther = m.EditedByOther,
            DeletedBy = Member(m.DeletedByUserId, profiles),
            DeletedAt = m.DeletedAt,
            PurgeAt = m.PurgeAt,
        };
    }
}
