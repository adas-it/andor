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

    protected override bool ScopeToLoggedUser => _currentUserService.GetCurrentUser().IsAuthenticated;

    /// <summary>The movements (not deleted), of the accounts the logged user belongs to when there is a user.</summary>
    private IQueryable<Andor.Accounts.Domain.FinancialMovements.FinancialMovement> Movements()
    {
        var movements = context.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>().AsNoTracking()
            .Where(x => !x.IsDeleted);
        if (!ScopeToLoggedUser)
        {
            return movements;
        }

        var userId = _currentUserService.GetCurrentUser().UserId;
        return movements.Where(x => x.Account != null && x.Account.Members.Any(m => m.UserId == userId));
    }

    /// <summary>
    /// The account with its auto-included collections, one query per collection. Joined in a single query they multiply
    /// every category by every sub-category, payment method and member (thousands of rows for one account), as in
    /// <see cref="CommandsAccountRepository"/>.
    /// </summary>
    public override async Task<Account?> GetByIdAsync(AccountId id, CancellationToken cancellationToken)
        => await Scoped()
            .AsNoTracking()
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<Account?> GetPartialAsync(AccountId id, AccountParts parts, CancellationToken cancellationToken)
        => await Partial(parts).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<Account?> GetPartialForMemberAsync(AccountId id, Guid userId, AccountParts parts,
        CancellationToken cancellationToken)
        => await Partial(parts).FirstOrDefaultAsync(x => x.Id == id && x.Members.Any(m => m.UserId == userId), cancellationToken);

    /// <summary>
    /// The account's own fields plus the asked parts, with the same include graph the auto-includes build (so a loaded
    /// part is identical to the one <see cref="GetByIdAsync"/> loads). Several collections are split into one query each.
    /// </summary>
    private IQueryable<Account> Partial(AccountParts parts)
    {
        var query = Scoped().AsNoTracking().IgnoreAutoIncludes();
        var collections = 0;

        if (parts.HasFlag(AccountParts.Currency))
            query = query.Include(x => x.Currency);

        if (parts.HasFlag(AccountParts.Members))
        {
            query = query.Include(x => x.Members);
            collections++;
        }

        if (parts.HasFlag(AccountParts.Invites))
        {
            query = query.Include(x => x.Invites);
            collections++;
        }

        if (parts.HasFlag(AccountParts.Categories))
        {
            query = query.Include(x => x.Categories).ThenInclude(x => x.Category);
            collections++;
        }

        if (parts.HasFlag(AccountParts.SubCategories))
        {
            query = query.Include(x => x.SubCategories).ThenInclude(x => x.SubCategory!.Category);
            collections++;
        }

        if (parts.HasFlag(AccountParts.PaymentMethods))
        {
            query = query.Include(x => x.PaymentMethods).ThenInclude(x => x.PaymentMethod);
            collections++;
        }

        return collections > 1 ? query.AsSplitQuery() : query;
    }

    /// <summary>
    /// The accounts of the logged user (membership and soft delete are filtered in SQL, so the page and the total are the
    /// user's), with what <c>AccountOutput</c> shows: currency, members and invites. Categories, subcategories and payment
    /// methods are not loaded.
    /// </summary>
    public async Task<SearchOutput<Account>> SearchAsync(SearchInput input, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.GetCurrentUser().UserId;
        var query = DbSet.AsNoTracking().Where(x => x.Members.Any(z => z.UserId == userId));

        if (!string.IsNullOrWhiteSpace(input.Search))
            query = query.Where(x => ((string?)x.Name ?? string.Empty).Contains(input.Search, StringComparison.CurrentCultureIgnoreCase));

        var total = await query.CountAsync(cancellationToken);

        if (!string.IsNullOrEmpty(input.OrderBy) &&
            typeof(Account).GetProperties().FirstOrDefault(x => x.Name.Equals(input.OrderBy, StringComparison.OrdinalIgnoreCase)) is { } field)
        {
            var parameter = Expression.Parameter(typeof(Account));
            var key = Expression.Lambda<Func<Account, object>>(Expression.Convert(Expression.Property(parameter, field.Name), typeof(object)), parameter);
            query = input.Order == SearchOrder.Desc ? query.OrderByDescending(key) : query.OrderBy(key);
        }

        var items = await query
            .IgnoreAutoIncludes()
            .Include(x => x.Currency)
            .Include(x => x.Members)
            .Include(x => x.Invites)
            .AsSplitQuery()
            .Skip(input.Page * input.PerPage)
            .Take(input.PerPage)
            .ToListAsync(cancellationToken);

        return new SearchOutput<Account>(input.Page, input.PerPage, total, items);
    }

    public async Task<IReadOnlyDictionary<AccountId, MovementDateRange>> GetMovementDateRangesAsync(
        IReadOnlyCollection<AccountId> accounts, CancellationToken cancellationToken)
    {
        if (accounts.Count == 0)
            return new Dictionary<AccountId, MovementDateRange>();

        var rows = await Movements()
            .Where(x => accounts.Contains(x.AccountId))
            .GroupBy(x => x.AccountId)
            .Select(g => new { g.Key, First = g.Min(x => x.Date), Last = g.Max(x => x.Date) })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(x => x.Key, x => new MovementDateRange(x.First, x.Last));
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountMovementsByPaymentMethodAsync(AccountId account,
        CancellationToken cancellationToken)
        => await Movements()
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
        var values = await Movements()
            .Where(x => x.AccountId == account && x.PaymentMethodId == paymentMethodId && x.Date >= start && x.Date < end)
            // a card cash advance uses the limit like a purchase
            .Where(x => x.Type == Andor.Accounts.Domain.MovementTypes.MovementType.MoneySpending ||
                        x.Type == Andor.Accounts.Domain.MovementTypes.MovementType.Transfer)
            .Select(x => x.Value)
            .ToListAsync(cancellationToken);
        return values.Sum();
    }

    public Task<bool> IsMemberOfAccountAsync(AccountId account, Guid member, CancellationToken cancellationToken)
        => DbSet.AnyAsync(x => x.Id == account && x.Members.Any(m => m.UserId == member), cancellationToken);
}