using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Domain.ValuesObjects;
using Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class FinancialMovementQueriesRepository :
    QueryHelper<FinancialMovement, FinancialMovementId>, IFinancialMovementQueriesRepository
{
    private readonly AccountsContext context;
    private readonly ICurrentUserService _currentUserService;

    public FinancialMovementQueriesRepository(AccountsContext context,
        ICurrentUserService currentUserService) : base(context)
    {
        this.context = context;
        _currentUserService = currentUserService;
        loggedUserFilter = x => x.Account != null && x.Account.Members.Any(z => z.UserId == _currentUserService.GetCurrentUser().UserId);
    }

    protected override bool ScopeToLoggedUser => _currentUserService.GetCurrentUser().IsAuthenticated;

    public async Task<SearchOutput<FinancialMovement>> SearchAsync(SearchInput input, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    public override async Task<FinancialMovement?> GetByIdAsync(FinancialMovementId id, CancellationToken cancellationToken)
        => await Scoped()
            .AsNoTracking()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Where(x => !x.IsDeleted)
            .FirstOrDefaultAsync(x => x.Id.Equals(id), cancellationToken);

    public async Task<List<FinancialMovement>> GetAllFinancialMovementsByMonth(AccountId accountId, Month month, Year year, CancellationToken cancellationToken)
    {
        return await Scoped()
            .AsNoTracking()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Where(x => x.AccountId == accountId && x.Date.Month == (int)month && x.Date.Year == (int)year)
            .Where(x => !x.IsDeleted)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<FinancialMovement> Full(bool includeDeleted)
    {
        var query = includeDeleted ? Scoped().IgnoreQueryFilters() : Scoped();
        return query.AsNoTracking()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .AsSplitQuery();
    }

    public Task<List<FinancialMovement>> GetMonthAsync(AccountId accountId, int year, int month, bool includeDeleted,
        CancellationToken cancellationToken)
        => Full(includeDeleted)
            .Where(x => x.AccountId == accountId && x.Date.Year == year && x.Date.Month == month)
            .Where(x => includeDeleted || !x.IsDeleted)
            .OrderByDescending(x => x.Date)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Names are stored encrypted, so the match is made here, on the account's movements of the period, and not by the database.
    /// </summary>
    public async Task<List<FinancialMovement>> SearchByNameAsync(AccountId accountId, string term, DateTime since, int take,
        CancellationToken cancellationToken)
    {
        var period = await Full(false)
            .Where(x => x.AccountId == accountId && !x.IsDeleted && x.Date >= since)
            .OrderByDescending(x => x.Date)
            .ToListAsync(cancellationToken);
        return period.Where(x => x.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).Take(take).ToList();
    }

    public Task<FinancialMovement?> GetAnyAsync(AccountId accountId, FinancialMovementId id, CancellationToken cancellationToken)
        => Full(true).FirstOrDefaultAsync(x => x.AccountId == accountId && x.Id == id, cancellationToken);

    public Task<List<FinancialMovement>> GetInvoicePurchasesAsync(AccountId accountId,
        Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId cardId, int year, int month, CancellationToken cancellationToken)
        => Full(false)
            .Where(x => x.AccountId == accountId && x.PaymentMethodId == cardId && x.InvoiceYear == year && x.InvoiceMonth == month)
            .OrderBy(x => x.Date)
            .ToListAsync(cancellationToken);

    public Task<List<FinancialMovement>> PayslipAsync(AccountId accountId, Guid payslipId, CancellationToken cancellationToken)
        => Full(includeDeleted: false)
            .Where(x => x.AccountId == accountId && x.PayslipId == payslipId && !x.IsDeleted)
            .ToListAsync(cancellationToken);

    public Task<List<FinancialMovement>> InstallmentSeriesAsync(AccountId accountId, Guid groupId, CancellationToken cancellationToken)
        => Scoped().AsNoTracking()
            .Include(x => x.Lines)
            .Where(x => x.AccountId == accountId && x.InstallmentGroupId == groupId && !x.IsDeleted)
            .OrderBy(x => x.InstallmentNumber)
            .ToListAsync(cancellationToken);

    public Task<IReadOnlySet<Domain.PaymentMethods.InvoicePeriod.Invoice>> SettledInvoicesAsync(AccountId accountId,
        Domain.PaymentMethods.ValueObjects.PaymentMethodId cardId, CancellationToken cancellationToken)
        => InvoiceSettlement.SettledAsync(Scoped().AsNoTracking().Where(x => x.AccountId == accountId && !x.IsDeleted),
            context.Set<Domain.PaymentMethods.CardInvoiceStatement>().AsNoTracking().Where(x => x.AccountId == accountId.Value), cardId,
            cancellationToken);

    public Task<List<FinancialMovement>> AdvanceRepaymentsAsync(AccountId accountId, FinancialMovementId advanceId,
        CancellationToken cancellationToken)
    {
        FinancialMovementId? parent = advanceId;
        return Scoped().AsNoTracking()
            .Where(x => x.AccountId == accountId && x.ParentMovementId == parent && x.PrincipalValue != null && !x.IsDeleted)
            .OrderBy(x => x.InstallmentNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<Dictionary<Guid, decimal>> InstallmentTotalsAsync(IReadOnlyCollection<Guid> groupIds,
        CancellationToken cancellationToken)
    {
        if (groupIds.Count == 0)
        {
            return [];
        }

        var groups = groupIds.Select(id => (Guid?)id).ToList();
        var rows = await Scoped().AsNoTracking()
            .Where(x => !x.IsDeleted && groups.Contains(x.InstallmentGroupId))
            .Select(x => new { x.InstallmentGroupId, x.Value })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(x => x.InstallmentGroupId.GetValueOrDefault()).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
    }

    public async Task<Dictionary<Guid, List<(Guid PaymentMethodId, decimal Value, int? Installments)>>> SplitPaymentsAsync(IReadOnlyCollection<Guid> rootIds,
        CancellationToken cancellationToken)
    {
        if (rootIds.Count == 0)
        {
            return [];
        }

        var roots = rootIds.Select(id => (FinancialMovementId?)FinancialMovementId.Load(id)).ToList();
        var rootKeys = rootIds.Select(FinancialMovementId.Load).ToList();
        var rows = await Scoped().AsNoTracking()
            .Where(x => !x.IsDeleted && x.SplitPayments != null && (rootKeys.Contains(x.Id) || roots.Contains(x.ParentMovementId)))
            .Select(x => new { x.Id, x.ParentMovementId, x.PaymentMethodId, x.Value, x.InstallmentTotal, x.CreatedAt })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(x => x.ParentMovementId is { } parent ? parent.Value : x.Id.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.ParentMovementId is null ? 0 : 1).ThenBy(x => x.CreatedAt)
                .GroupBy(x => x.PaymentMethodId.Value) // the installments of a card payment are one payment
                .Select(p => (p.Key, p.Sum(x => x.Value), p.Max(x => x.InstallmentTotal))).ToList());
    }

    public async Task<Dictionary<Guid, CashbackCreditState>> CashbackCreditsAsync(IReadOnlyCollection<Guid> purchaseIds,
        CancellationToken cancellationToken)
    {
        if (purchaseIds.Count == 0)
        {
            return [];
        }

        var purchases = purchaseIds.Select(id => (FinancialMovementId?)FinancialMovementId.Load(id)).ToList();
        var rows = await Scoped().AsNoTracking()
            .Where(x => !x.IsDeleted && x.IsCashbackCredit && purchases.Contains(x.ParentMovementId))
            .Select(x => new { x.ParentMovementId, x.Id, x.Status })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(x => x.ParentMovementId.GetValueOrDefault().Value)
            .ToDictionary(g => g.Key,
                g => new CashbackCreditState(g.First().Id.Value, g.First().Status == Domain.MovementStatuses.MovementStatus.Accomplished));
    }

    public async Task<Dictionary<Guid, Guid>> LiveChildrenAsync(IReadOnlyCollection<Guid> parentIds, CancellationToken cancellationToken)
    {
        if (parentIds.Count == 0)
        {
            return [];
        }

        var parents = parentIds.Select(id => (FinancialMovementId?)FinancialMovementId.Load(id)).ToList();
        var rows = await Scoped().AsNoTracking()
            .Where(x => !x.IsDeleted && x.PrincipalValue == null && parents.Contains(x.ParentMovementId))
            .Select(x => new { x.ParentMovementId, x.Id, x.CreatedAt })
            .ToListAsync(cancellationToken);
        return rows
            .Where(x => x.ParentMovementId is not null)
            .GroupBy(x => x.ParentMovementId.GetValueOrDefault().Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.CreatedAt).First().Id.Value);
    }

    public async Task<Dictionary<(Guid CardId, int Year, int Month), int>> CountInvoicePurchasesAsync(AccountId accountId,
        IReadOnlyCollection<(Guid CardId, int Year, int Month)> invoices, CancellationToken cancellationToken)
    {
        var result = new Dictionary<(Guid, int, int), int>();
        foreach (var (cardId, year, month) in invoices.Distinct())
        {
            var card = Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId.Load(cardId);
            result[(cardId, year, month)] = await Scoped().AsNoTracking()
                .CountAsync(x => x.AccountId == accountId && x.PaymentMethodId == card && x.InvoiceYear == year && x.InvoiceMonth == month,
                    cancellationToken);
        }

        return result;
    }

    public Task<List<FinancialMovementEvent>> GetEventsAsync(FinancialMovementId id, CancellationToken cancellationToken)
        => context.Set<FinancialMovementEvent>().AsNoTracking()
            .Where(x => x.FinancialMovementId == id.Value)
            .OrderByDescending(x => x.OccurredAt)
            .ToListAsync(cancellationToken);
}
