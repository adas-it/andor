using System.Linq.Expressions;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class AccountQueriesRepository : QueryHelper<Account, AccountId>, IAccountQueriesRepository
{
    private readonly AccountsContext context;
    private readonly ICurrentUserService _currentUserService;

    public AccountQueriesRepository(AccountsContext context,
        ICurrentUserService currentUserService) : base(context)
    {
        this.context = context;
        this._currentUserService = currentUserService;

        loggedUserFilter = x => x.Members.Any(z => z.UserId == _currentUserService.GetCurrentUser().UserId);
    }

    /// <summary>
    /// The account with its auto-included collections, one query per collection. Joined in a single query they multiply
    /// every category by every sub-category, payment method and member (thousands of rows for one account), as in
    /// <see cref="CommandsAccountRepository"/>.
    /// </summary>
    public override async Task<Account?> GetByIdAsync(AccountId id, CancellationToken cancellationToken)
        => await DbSet
            .AsNoTracking()
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<SearchOutput<Account>> SearchAsync(SearchInput input, CancellationToken cancellationToken)
    {
        Expression<Func<Account, bool>> where = x => true;

        if (!string.IsNullOrWhiteSpace(input.Search))
            where = x => ((string?)x.Name ?? string.Empty).Contains(input.Search, StringComparison.CurrentCultureIgnoreCase);

        var items = GetManyPaginated(where,
                input.OrderBy,
                input.Order,
                input.Page,
                input.PerPage,
                out var total)
            .ToList();

        return Task.FromResult(new SearchOutput<Account>(input.Page, input.PerPage, total, items));
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountMovementsByPaymentMethodAsync(AccountId account,
        CancellationToken cancellationToken)
        => await context.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == account)
            .GroupBy(x => x.PaymentMethodId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key.Value, x => x.Count, cancellationToken);

    public async Task<decimal> SumExpensesAsync(AccountId account,
        Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId paymentMethodId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken)
    {
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var values = await context.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == account && x.PaymentMethodId == paymentMethodId && x.Date >= start && x.Date < end)
            .Where(x => x.Type == Andor.Accounts.Domain.MovementTypes.MovementType.MoneySpending)
            .Select(x => x.Value)
            .ToListAsync(cancellationToken);
        return values.Sum();
    }

    public Task<bool> IsMemberOfAccountAsync(AccountId account, Guid member, CancellationToken cancellationToken)
        => context.Set<AccountUser>().AnyAsync(
            x => x.AccountId == account &&
                 x.UserId == member, cancellationToken);
}