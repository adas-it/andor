using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Queries;

public class AccountFinancialMovementsQueriesService(
    IAccountQueriesRepository accountQueriesRepository,
    IFinancialMovementQueriesRepository movements,
    IMovementOutputBuilder builder,
    IMovementAttachmentsReader attachments,
    IMemberProfileRepository members,
    ICurrentUserService currentUserService,
    Entitlements.IHistoryWindowService history) : IAccountFinancialMovementsQueriesService
{
    private static ErrorModel NoAccess(AccountId accountId)
        => new(ApplicationErrorCode.New(12228), $"Account with ID '{accountId}' not found or user does not have access.");

    private static ErrorModel NotFound(FinancialMovementId id)
        => new(ApplicationErrorCode.New(12229), $"Financial movement with ID '{id}' not found.");

    /// <summary>The account when the user is a member of it, with only the asked parts loaded; null otherwise.</summary>
    private async Task<Account?> AccountOfMemberAsync(AccountId accountId, AccountParts parts, CancellationToken cancellationToken)
        => await accountQueriesRepository.GetPartialForMemberAsync(accountId, currentUserService.GetCurrentUser().UserId, parts,
            cancellationToken);

    public async Task<ApplicationResult<ListFinancialMovementsOutput?>> GetByAccountIdAndFinancialMovementAsync(ListFinancialMovementsQuery query,
        CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(query.AccountId, AccountParts.Classification, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<ListFinancialMovementsOutput?>.Failure([NoAccess(query.AccountId)]);
        }

        var window = await history.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
        if (query.InvoiceYear is null && window.IsLocked(query.Year, query.Month))
        {
            return ApplicationResult<ListFinancialMovementsOutput?>.Success()
                .SetData(new ListFinancialMovementsOutput(query.Page, query.PerPage, 0, []) { Locked = true });
        }

        var all = query is { CardId: { } card, InvoiceYear: { } invoiceYear, InvoiceMonth: { } invoiceMonth }
            ? await movements.GetInvoicePurchasesAsync(query.AccountId, Domain.PaymentMethods.ValueObjects.PaymentMethodId.Load(card),
                invoiceYear, invoiceMonth, cancellationToken)
            : await movements.GetMonthAsync(query.AccountId, query.Year, query.Month, includeDeleted: true, cancellationToken);
        var live = all.Where(x => !x.IsDeleted).ToList();
        var now = DateTime.UtcNow;
        var deleted = all.Where(x => x.IsInTrash(now)).ToList();

        var filtered = Filter(query.Audit == "deleted" ? deleted : live, query).ToList();
        if (query.Audit == "edited_by_others")
        {
            filtered = filtered.Where(x => x.EditedByOther).ToList();
        }

        filtered = (query.Order == SearchOrder.Asc ? filtered.OrderBy(x => x.Date) : filtered.OrderByDescending(x => x.Date)).ToList();
        var shown = query.Audit == "deleted" ? deleted : live;
        var grouped = MovementRows.Of(filtered, shown);
        var rows = filtered.Where(x => !grouped.Folded.Contains(x.Id)).ToList();
        var page = rows.Skip(query.Page * query.PerPage).Take(query.PerPage).ToList();

        var folded = page.SelectMany(x => grouped.DeductionsOf(x.Id)).ToList();
        var files = await attachments.ListAsync(page.Concat(folded).Select(x => x.Id.Value).ToList(), cancellationToken);
        var built = await builder.BuildAsync(account, page.Concat(folded).ToList(), files, cancellationToken);
        var items = built.Take(page.Count).ToList();
        grouped.Attach(items, built.Skip(page.Count).ToList());
        await AddInvoicePurchaseCountsAsync(query.AccountId, page, items, cancellationToken);

        var summary = await SummaryAsync(live, deleted, filtered.Where(x => !x.IsDeleted).ToList(), cancellationToken);
        // the totals add up every movement; the counts are of rows, where a payslip or an advance is one
        var foldedLive = MovementRows.Of(live, live).Folded.Count;
        summary = summary with
        {
            Month = summary.Month with { Count = summary.Month.Count - foldedLive },
            Filtered = summary.Filtered with
            {
                Count = summary.Filtered.Count - (query.Audit == "deleted" ? 0 : grouped.Folded.Count),
            },
        };
        var output = new ListFinancialMovementsOutput(query.Page, query.PerPage, rows.Count, items) { Summary = summary };

        return ApplicationResult<ListFinancialMovementsOutput?>.Success().SetData(output);
    }

    private static IEnumerable<FinancialMovement> Filter(IEnumerable<FinancialMovement> source, ListFinancialMovementsQuery query)
    {
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            source = source.Where(x => x.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                       (x.Description ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        if (query.MemberId is { } member)
        {
            source = source.Where(x => x.CreatedByUserId == member);
        }

        if (query.CardId is { } cardId)
        {
            source = source.Where(x => x.PaymentMethodId.Value == cardId);
        }

        if (query.DateFrom is { } from)
        {
            source = source.Where(x => DateOnly.FromDateTime(x.Date) >= from);
        }

        if (query.DateTo is { } to)
        {
            source = source.Where(x => DateOnly.FromDateTime(x.Date) <= to);
        }

        if (query.MinValue is { } min)
        {
            source = source.Where(x => x.Value >= min);
        }

        if (query.MaxValue is { } max)
        {
            source = source.Where(x => x.Value <= max);
        }

        if (query.SubCategoryId is { } subCategoryId)
        {
            source = source.Where(x => x.SubCategoryId?.Value == subCategoryId || x.Lines.Any(l => l.SubCategoryId.Value == subCategoryId));
        }

        if (query.CategoryId is { } categoryId)
        {
            source = source.Where(x => x.SubCategory?.CategoryId.Value == categoryId ||
                                       x.Lines.Any(l => l.SubCategory?.CategoryId.Value == categoryId));
        }

        // a card cash advance is on the card (its invoice), like a purchase
        source = query.Payment switch
        {
            "card" => source.Where(x => x.IsOnCardInvoice),
            "invoice_payment" => source.Where(x => x.IsInvoicePayment),
            "account" => source.Where(x => !x.IsOnCardInvoice && !x.IsInvoicePayment),
            _ => source,
        };

        source = query.Type switch
        {
            "expense" => source.Where(x => x.Type == MovementType.MoneySpending),
            "income" => source.Where(x => x.Type == MovementType.MoneyDeposit && !x.ReducesSpending),
            "transfer" => source.Where(x => x.Type == MovementType.Transfer),
            _ => source,
        };

        source = query.Status switch
        {
            "realized" => source.Where(x => x.Status == MovementStatus.Accomplished),
            "planned" => source.Where(x => x.Status != MovementStatus.Accomplished),
            _ => source,
        };

        return source;
    }

    /// <summary>
    /// <c>month</c>: expenses and income that count in the result (no invoice payment, its card purchases are already
    /// there; no transfer), count, expenses by member and the transfers apart, ignoring filters. <c>filtered</c>: balance
    /// effect (realized; a cash advance enters it), what lands on card invoices (purchases and cash advances), planned effect.
    /// </summary>
    private async Task<MovementsSummaryOutput> SummaryAsync(List<FinancialMovement> live, List<FinancialMovement> deleted,
        List<FinancialMovement> filtered, CancellationToken cancellationToken)
    {
        // a cashback credit is negative spending, and not a movement of its own in the counts
        var expenses = live.Where(x => x.ResultType == MovementType.MoneySpending && x.CountsInResult).ToList();
        var transfers = live.Where(x => x.IsTransfer).ToList();
        var byMember = expenses.GroupBy(x => x.CreatedByUserId).ToList();
        var profiles = await members.GetManyAsync(byMember.Select(g => g.Key).ToList(), cancellationToken);

        static decimal Signed(FinancialMovement m) => m.Type == MovementType.MoneyDeposit || m.IsTransfer ? m.Value : -m.Value;

        return new MovementsSummaryOutput(
            new MovementsMonthSummary(
                expenses.Sum(x => x.ResultValue),
                live.Where(x => x.ResultType == MovementType.MoneyDeposit).Sum(x => x.Value),
                live.Count(x => !x.IsCashbackCredit),
                byMember.Select(g => new MovementsMemberTotal(g.Key.ToString(),
                        profiles.GetValueOrDefault(g.Key)?.Name ?? MemberProfile.Unknown, g.Sum(x => x.ResultValue)))
                    .OrderByDescending(x => x.Expenses).ToList())
            {
                Transfers = new MovementsTransfersTotal(transfers.Count, transfers.Sum(x => x.Value)),
                // a cashback is only saved once received
                Savings = live.Sum(x => x.Cashback is null ? x.Discount?.Value ?? 0 : 0) +
                          live.Where(x => x.IsCashbackCredit && x.Status == MovementStatus.Accomplished).Sum(x => x.Value),
            },
            new MovementsFilteredSummary(
                filtered.Count(x => !x.IsCashbackCredit),
                filtered.Where(x => x.AffectsBalance && x.Status == MovementStatus.Accomplished).Sum(Signed),
                filtered.Where(x => x.IsOnCardInvoice).Sum(x => x.Type == MovementType.MoneyDeposit ? -x.Value : x.Value),
                filtered.Where(x => x.AffectsBalance && x.Status != MovementStatus.Accomplished).Sum(Signed)),
            new MovementsAuditCounts(live.Count(x => x.EditedByOther && !x.IsCashbackCredit), deleted.Count(x => !x.IsCashbackCredit)));
    }

    private async Task AddInvoicePurchaseCountsAsync(AccountId accountId, List<FinancialMovement> page, List<FinancialMovementOutput> items,
        CancellationToken cancellationToken)
    {
        var keys = page.Where(x => x.IsInvoicePayment && x.InvoiceCardId != null && x.InvoiceYear != null && x.InvoiceMonth != null)
            .Select(x => (x.InvoiceCardId!.Value.Value, x.InvoiceYear!.Value, x.InvoiceMonth!.Value))
            .ToList();
        if (keys.Count == 0)
        {
            return;
        }

        var counts = await movements.CountInvoicePurchasesAsync(accountId, keys, cancellationToken);
        foreach (var item in items.Where(x => x.IsInvoicePayment && x.Invoice != null))
        {
            item.InvoicePurchaseCount = counts.GetValueOrDefault((Guid.Parse(item.Invoice!.CardId), item.Invoice.Year, item.Invoice.Month));
        }
    }

    public async Task<ApplicationResult<FinancialMovementOutput?>> GetByAccountIdAndFinancialMovementIdAsync(AccountId accountId,
        FinancialMovementId financialMovementId, CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<FinancialMovementOutput?>.Failure([NoAccess(accountId)]);
        }

        var movement = await movements.GetAnyAsync(accountId, financialMovementId, cancellationToken);
        if (movement is null)
        {
            return ApplicationResult<FinancialMovementOutput?>.Failure([NotFound(financialMovementId)]);
        }

        var files = await attachments.ListAsync([movement.Id.Value], cancellationToken);
        var output = (await builder.BuildAsync(account, [movement], files, cancellationToken))[0];
        return ApplicationResult<FinancialMovementOutput?>.Success().SetData(output);
    }

    public async Task<ApplicationResult<List<FinancialMovementOutput>?>> GetPayslipAsync(AccountId accountId,
        FinancialMovementId financialMovementId, CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<List<FinancialMovementOutput>?>.Failure([NoAccess(accountId)]);
        }

        var movement = await movements.GetAnyAsync(accountId, financialMovementId, cancellationToken);
        if (movement is null)
        {
            return ApplicationResult<List<FinancialMovementOutput>?>.Failure([NotFound(financialMovementId)]);
        }

        var lines = movement.PayslipId is { } payslip ? await movements.PayslipAsync(accountId, payslip, cancellationToken) : [];
        var ordered = lines.OrderByDescending(x => x.Type == MovementType.MoneyDeposit).ThenByDescending(x => x.Value).ToList();
        var files = await attachments.ListAsync(ordered.Select(x => x.Id.Value).ToList(), cancellationToken);
        return ApplicationResult<List<FinancialMovementOutput>?>.Success()
            .SetData([.. await builder.BuildAsync(account, ordered, files, cancellationToken)]);
    }

    public async Task<ApplicationResult<List<MovementInvoiceOutput>?>> GetPaidInvoicesAsync(AccountId accountId,
        Domain.PaymentMethods.ValueObjects.PaymentMethodId cardId, CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<List<MovementInvoiceOutput>?>.Failure([NoAccess(accountId)]);
        }

        var paid = await movements.SettledInvoicesAsync(accountId, cardId, cancellationToken);
        return ApplicationResult<List<MovementInvoiceOutput>?>.Success().SetData(paid
            .OrderBy(x => (x.Year, x.Month))
            .Select(x => new MovementInvoiceOutput(cardId.Value.ToString(), x.Year, x.Month))
            .ToList());
    }

    public async Task<ApplicationResult<List<InstallmentSeriesRowOutput>?>> GetInstallmentSeriesAsync(AccountId accountId,
        FinancialMovementId financialMovementId, CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<List<InstallmentSeriesRowOutput>?>.Failure([NoAccess(accountId)]);
        }

        var movement = await movements.GetAnyAsync(accountId, financialMovementId, cancellationToken);
        if (movement is null)
        {
            return ApplicationResult<List<InstallmentSeriesRowOutput>?>.Failure([NotFound(financialMovementId)]);
        }

        // a card cash advance has no place in the series: its installments are its children
        var series = movement.IsRepaidInInstallments
            ? await movements.AdvanceRepaymentsAsync(accountId, movement.Id, cancellationToken)
            : movement.Installment is { } installment
                ? await movements.InstallmentSeriesAsync(accountId, installment.GroupId, cancellationToken)
                : [];
        var paid = new Dictionary<Guid, IReadOnlySet<InvoicePeriod.Invoice>>();
        foreach (var card in series.Where(x => x.InvoiceYear is not null).Select(x => x.PaymentMethodId).Distinct())
        {
            paid[card.Value] = await movements.SettledInvoicesAsync(accountId, card, cancellationToken);
        }

        return ApplicationResult<List<InstallmentSeriesRowOutput>?>.Success().SetData(series.Select(x => new InstallmentSeriesRowOutput(
            x.Id.Value.ToString(), x.InstallmentNumber!.Value, x.InstallmentTotal!.Value, x.Date, x.Value,
            x is { InvoiceYear: { } year, InvoiceMonth: { } month } && x.PaymentMethodId is var card
                ? new MovementInvoiceOutput(card.Value.ToString(), year, month)
                : null,
            x.Status.Key, x.PrincipalValue)
        {
            Lines = x.Lines.OrderBy(l => l.Order).Select(l => new InstallmentSeriesLineOutput(l.SubCategoryId.ToString(), l.Value)).ToList(),
            InvoiceIsManual = x.InvoiceIsManual,
            Paid = x is { InvoiceYear: { } y, InvoiceMonth: { } m }
                ? paid[x.PaymentMethodId.Value].Contains(new InvoicePeriod.Invoice(y, m))
                : x.Status == MovementStatus.Accomplished,
        }).ToList());
    }

    public async Task<ApplicationResult<List<InvoicePurchaseOutput>?>> GetInvoicePurchasesAsync(AccountId accountId,
        FinancialMovementId financialMovementId, CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<List<InvoicePurchaseOutput>?>.Failure([NoAccess(accountId)]);
        }

        var payment = await movements.GetAnyAsync(accountId, financialMovementId, cancellationToken);
        if (payment is not { IsInvoicePayment: true, InvoiceCardId: { } card, InvoiceYear: { } year, InvoiceMonth: { } month })
        {
            return ApplicationResult<List<InvoicePurchaseOutput>?>.Failure([NotFound(financialMovementId)]);
        }

        var purchases = await movements.GetInvoicePurchasesAsync(accountId, card, year, month, cancellationToken);
        var profiles = await members.GetManyAsync(purchases.Select(x => x.CreatedByUserId).Distinct().ToList(), cancellationToken);
        var items = await builder.BuildAsync(account, purchases, null, cancellationToken);

        return ApplicationResult<List<InvoicePurchaseOutput>?>.Success().SetData(items.Select((x, i) => new InvoicePurchaseOutput(
            x.Id.ToString(), x.Date, x.Name, x.Category?.Name, x.SubCategory?.Name,
            MovementOutputBuilder.Member(purchases[i].CreatedByUserId, profiles),
            purchases[i].Type == MovementType.MoneyDeposit ? -x.Value : x.Value, x.Category?.Icon, x.Category?.Color)
        {
            Kind = purchases[i].IsCardCashAdvance || purchases[i].IsAdvanceRepayment ? "cash_advance"
                : purchases[i].Type == MovementType.MoneyDeposit ? "credit" : "purchase",
        }).ToList());
    }

    /// <summary>
    /// "LANÇADOS ANTES": names of the last 12 months (compared upper-case, without changing the data), the most used
    /// first; the latest movement of each name is the template the form copies (category or split, method, value).
    /// </summary>
    public async Task<ApplicationResult<List<NameSuggestionOutput>?>> NameSuggestionsAsync(AccountId accountId, string? term,
        CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<List<NameSuggestionOutput>?>.Failure([NoAccess(accountId)]);
        }

        var text = term?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return ApplicationResult<List<NameSuggestionOutput>?>.Success().SetData([]);
        }

        var found = await movements.SearchByNameAsync(accountId, text, DateTime.UtcNow.AddMonths(-12), 500, cancellationToken);
        var groups = found
            .Where(x => !x.IsCashbackCredit)
            .GroupBy(x => Andor.Accounts.Application.Import.MovementNames.Normalize(x.Name))
            .Select(g => (Latest: g.OrderByDescending(x => x.Date).First(), Count: g.Count()))
            .OrderByDescending(g => g.Latest.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(g => g.Count)
            .ThenByDescending(g => g.Latest.Date)
            .Take(5)
            .ToList();
        var templates = groups.Select(g => g.Latest).ToList();
        var files = await attachments.ListAsync(templates.Select(x => x.Id.Value).ToList(), cancellationToken);
        var outputs = await builder.BuildAsync(account, templates, files, cancellationToken);

        return ApplicationResult<List<NameSuggestionOutput>?>.Success().SetData(groups.Select((g, i) =>
            new NameSuggestionOutput(g.Latest.Name, g.Count, g.Latest.Date.Day, g.Latest.Date, outputs[i])).ToList());
    }

    public async Task<ApplicationResult<List<MovementHistoryEventOutput>?>> GetHistoryAsync(AccountId accountId,
        FinancialMovementId financialMovementId, bool canEdit, CancellationToken cancellationToken)
    {
        var account = await AccountOfMemberAsync(accountId, AccountParts.None, cancellationToken);
        if (account == null)
        {
            return ApplicationResult<List<MovementHistoryEventOutput>?>.Failure([NoAccess(accountId)]);
        }

        var movement = await movements.GetAnyAsync(accountId, financialMovementId, cancellationToken);
        if (movement is null)
        {
            return ApplicationResult<List<MovementHistoryEventOutput>?>.Failure([NotFound(financialMovementId)]);
        }

        var events = await movements.GetEventsAsync(financialMovementId, cancellationToken);
        var revertable = Actors.AccountActor.RevertableEdit(events);
        var profiles = await members.GetManyAsync(events.Select(e => e.ActorUserId).OfType<Guid>().Distinct().ToList(), cancellationToken);

        return ApplicationResult<List<MovementHistoryEventOutput>?>.Success().SetData(events.Select(e => new MovementHistoryEventOutput(
            e.Id.ToString(),
            MovementOutputBuilder.Member(e.ActorUserId, profiles),
            ActionCode(e.Action),
            OriginCode(e.Origin),
            e.OriginDetail,
            e.OccurredAt,
            e.Diffs.Select(d => new MovementHistoryDiffOutput(d.Field, d.From, d.To, d.FromId, d.ToId)).ToList(),
            e.FileName,
            e.RevertOfEventId?.ToString(),
            canEdit && !movement.IsDeleted && revertable?.Id == e.Id)).ToList());
    }

    public static string ActionCode(MovementEventAction action) => action switch
    {
        MovementEventAction.Created => "created",
        MovementEventAction.Edited => "edited",
        MovementEventAction.StatusChanged => "status_changed",
        MovementEventAction.AttachmentAdded => "attachment_added",
        MovementEventAction.AttachmentRemoved => "attachment_removed",
        MovementEventAction.Deleted => "deleted",
        MovementEventAction.Restored => "restored",
        _ => "reverted",
    };

    public static string OriginCode(MovementEventOrigin origin) => origin switch
    {
        MovementEventOrigin.Mobile => "mobile",
        MovementEventOrigin.System => "system",
        MovementEventOrigin.PdfImportAi => "pdf_import_ai",
        MovementEventOrigin.SpreadsheetImport => "spreadsheet_import",
        MovementEventOrigin.Recurrence => "recurrence",
        _ => "web",
    };
}

/// <summary>Attachments per movement for the list (filled by the attachments feature; empty until then).</summary>
public interface IMovementAttachmentsReader
{
    Task<IReadOnlyDictionary<Guid, List<MovementAttachmentOutput>>> ListAsync(IReadOnlyCollection<Guid> movementIds,
        CancellationToken cancellationToken);
}
