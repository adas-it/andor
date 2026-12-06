using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Queries;

/// <summary>
/// Payment methods of the account with kind, card fields, holder, usage and the open invoice. The pickers get only the
/// active ones; the settings screen asks <c>includeInactive</c>. No items = empty list.
/// </summary>
public class AccountPaymentMethodQueriesService(IAccountQueriesRepository accountQueriesRepository,
    IMemberProfileRepository members,
    ICurrentUserService currentUserService,
    TimeProvider clock) : IAccountPaymentMethodQueriesService
{
    public async Task<ApplicationResult<ListPaymentMethodsOutput?>> GetByAccountIdAndPaymentMethodAsync(ListPaymentMethodsQuery query, CancellationToken cancellationToken)
    {
        var user = currentUserService.GetCurrentUser();
        var account = await accountQueriesRepository.GetPartialForMemberAsync(query.AccountId, user.UserId,
            AccountParts.Currency | AccountParts.PaymentMethods, cancellationToken);

        if (account == null)
        {
            return ApplicationResult<ListPaymentMethodsOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12226),
                $"Account with ID '{query.AccountId}' not found or user does not have access.")]);
        }

        var links = account.ActivePaymentMethodLinks()
            .Where(x => query.IncludeInactive || x.IsActive)
            .Where(x => x.EffectiveName.Contains(query.Search ?? string.Empty, StringComparison.OrdinalIgnoreCase));

        if (query.Kind.HasValue)
        {
            links = links.Where(x => (int)x.RequiredPaymentMethod.Kind == query.Kind.Value);
        }

        var outputs = await ToOutputsAsync(account, links.ToList(), cancellationToken);
        var ordered = (query.Order == SearchOrder.Desc
            ? outputs.OrderByDescending(x => x.Name)
            : outputs.OrderBy(x => x.Order ?? int.MaxValue).ThenBy(x => x.Name)).ToList();

        var output = new ListPaymentMethodsOutput(query.Page, query.PerPage, ordered.Count,
            ordered.Skip(query.Page * query.PerPage).Take(query.PerPage).ToList());

        return ApplicationResult<ListPaymentMethodsOutput?>.Success().SetData(output);
    }

    public async Task<ApplicationResult<PaymentMethodOutput?>> GetByAccountIdAndPaymentMethodIdAsync(AccountId accountId, PaymentMethodId paymentMethodId, CancellationToken cancellationToken)
    {
        var user = currentUserService.GetCurrentUser();
        var account = await accountQueriesRepository.GetPartialForMemberAsync(accountId, user.UserId,
            AccountParts.Currency | AccountParts.PaymentMethods, cancellationToken);

        if (account == null)
        {
            return ApplicationResult<PaymentMethodOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12226),
                $"Account with ID '{accountId}' not found or user does not have access.")]);
        }

        var link = account.ActivePaymentMethodLinks().FirstOrDefault(x => x.PaymentMethodId == paymentMethodId);
        if (link is null)
        {
            return ApplicationResult<PaymentMethodOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12227),
                $"Payment method with ID '{paymentMethodId}' not found for account with ID '{accountId}'.")]);
        }

        var outputs = await ToOutputsAsync(account, [link], cancellationToken);
        return ApplicationResult<PaymentMethodOutput?>.Success().SetData(outputs[0]);
    }

    private async Task<List<PaymentMethodOutput>> ToOutputsAsync(Account account, IReadOnlyList<AccountPaymentMethod> links,
        CancellationToken cancellationToken)
    {
        var usage = await accountQueriesRepository.CountMovementsByPaymentMethodAsync(account.Id, cancellationToken);
        var holders = links.Select(x => x.RequiredPaymentMethod.HolderUserId).OfType<Guid>().Distinct().ToList();
        var profiles = await members.GetManyAsync(holders, cancellationToken);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        var outputs = new List<PaymentMethodOutput>(links.Count);
        foreach (var link in links)
        {
            OpenInvoiceOutput? openInvoice = null;
            var pm = link.RequiredPaymentMethod;
            if (pm is { IsCredit: true, ClosingDay: { } closing, DueDay: { } due })
            {
                var invoice = InvoicePeriod.Open(today, closing);
                var (from, to) = InvoicePeriod.Window(invoice.Year, invoice.Month, closing);
                var used = await accountQueriesRepository.SumExpensesAsync(account.Id, pm.Id, from, to, cancellationToken);
                openInvoice = new OpenInvoiceOutput(invoice.Year, invoice.Month, from, to,
                    InvoicePeriod.DueDate(invoice.Year, invoice.Month, closing, due), used);
            }

            outputs.Add(link.ToPaymentMethodOutput(account, profiles, usage.GetValueOrDefault(pm.Id.Value), openInvoice));
        }

        return outputs;
    }
}
