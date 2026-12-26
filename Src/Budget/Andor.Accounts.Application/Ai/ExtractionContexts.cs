using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Application.Ai;

/// <summary>What a document may be resolved to in an account: its categories, methods and known names.</summary>
public interface IExtractionContexts
{
    Task<ExtractionContext> GetAsync(AccountId accountId, string currency, DateOnly today, CancellationToken cancellationToken);
}

public sealed class ExtractionContexts(
    IAccountSubCategoriesQueriesService subCategories,
    IAccountPaymentMethodQueriesService paymentMethods,
    IAiDraftRepository drafts) : IExtractionContexts
{
    public const int MaxKnownMerchants = 50;

    private static string KindCode(int kind) => (PaymentMethodKind)kind switch
    {
        PaymentMethodKind.Cash => "cash",
        PaymentMethodKind.Debit => "debit",
        PaymentMethodKind.Credit => "credit",
        PaymentMethodKind.Pix => "pix",
        PaymentMethodKind.Transfer => "transfer",
        PaymentMethodKind.AutomaticDebit => "automatic_debit",
        PaymentMethodKind.Boleto => "boleto",
        PaymentMethodKind.WithheldAtSource => "withheld_at_source",
        PaymentMethodKind.InvoicePayment => "invoice_payment",
        PaymentMethodKind.MbWay => "mbway",
        PaymentMethodKind.MultibancoReference => "multibanco",
        _ => "other",
    };

    public async Task<ExtractionContext> GetAsync(AccountId accountId, string currency, DateOnly today,
        CancellationToken cancellationToken)
    {
        var subs = (await subCategories.GetByAccountIdAndSubCategoryAsync(
            new ListSubCategoriesQuery { AccountId = accountId, Page = 0, PerPage = 1000 }, cancellationToken)).Data?.Items ?? [];
        var methods = (await paymentMethods.GetByAccountIdAndPaymentMethodAsync(
            new ListPaymentMethodsQuery { AccountId = accountId, Page = 0, PerPage = 1000 }, cancellationToken)).Data?.Items ?? [];

        var contextSubs = subs.Select(s =>
        {
            var (from, to) = PeriodText.Both((s.ValidFrom, s.ValidTo), (s.Category.ValidFrom, s.Category.ValidTo));
            return new ContextSubCategory(Guid.Parse(s.Id), s.Name, Guid.Parse(s.Category.Id), s.Category.Name,
                s.Category.Type.Key == MovementType.MoneyDeposit.Key ? "income" : "expense", s.Category.Avatar, s.Category.Color)
            { ValidFrom = from, ValidTo = to };
        }).ToList();
        var contextMethods = methods.Where(m => m.IsActive && m.IsAvailable)
            .Select(m => new ContextPaymentMethod(Guid.Parse(m.Id), m.Name, m.Kind, KindCode(m.Kind), m.ClosingDay, m.DueDay, m.Color, m.Last4)
            {
                ValidFrom = PeriodText.Month(m.ValidFrom),
                ValidTo = PeriodText.Month(m.ValidTo),
            })
            .ToList();

        var known = (await drafts.KnownMerchantsAsync(accountId.Value, today.ToDateTime(TimeOnly.MinValue).AddMonths(-12),
                MaxKnownMerchants, cancellationToken))
            .Select(k => k with
            {
                SubCategoryId = contextSubs.Any(s => s.Id == k.SubCategoryId) ? k.SubCategoryId : null,
                PaymentMethodId = contextMethods.Any(m => m.Id == k.PaymentMethodId) ? k.PaymentMethodId : null,
            })
            .ToList();

        return new ExtractionContext(currency, today, contextSubs, contextMethods, known);
    }
}
