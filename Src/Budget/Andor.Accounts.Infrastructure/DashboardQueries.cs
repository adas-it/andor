using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure;

public sealed class DashboardQueries(AccountsContext context) : IDashboardQueries
{
    private IQueryable<FinancialMovement> Full(Guid accountId)
    {
        var account = AccountId.Load(accountId);
        return context.Set<FinancialMovement>().AsNoTracking()
            .Include(x => x.SubCategory).ThenInclude(x => x!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory).ThenInclude(x => x.Category)
            .Include(x => x.PaymentMethod)
            .AsSplitQuery()
            .Where(x => x.AccountId == account && !x.IsDeleted);
    }

    public Task<List<FinancialMovement>> BetweenAsync(Guid accountId, DateTime from, DateTime to, CancellationToken cancellationToken)
        => Full(accountId).Where(x => x.Date >= from && x.Date < to).ToListAsync(cancellationToken);

    public async Task<decimal> BalanceBeforeAsync(Guid accountId, DateTime before, CancellationToken cancellationToken)
    {
        var account = AccountId.Load(accountId);
        var realized = MovementStatus.Accomplished;
        var rows = await context.Set<FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == account && !x.IsDeleted && x.Date < before && x.Status == realized)
            .Where(x => x.PaymentMethod != null && x.PaymentMethod.Kind != PaymentMethodKind.Credit)
            .GroupBy(x => x.Type)
            .Select(g => new { g.Key, Total = g.Sum(x => x.Value) })
            .ToListAsync(cancellationToken);
        return rows.Sum(r => r.Key == MovementType.MoneyDeposit ? r.Total : -r.Total);
    }

    public Task<List<FinancialMovement>> InvoicePaymentsAsync(Guid accountId, int fromIndex, int toIndex, CancellationToken cancellationToken)
        => Full(accountId)
            .Where(x => x.PaymentMethod != null && x.PaymentMethod.Kind == PaymentMethodKind.InvoicePayment && x.InvoiceCardId != null && x.InvoiceYear != null)
            .Where(x => (x.InvoiceYear!.Value * 12) + x.InvoiceMonth!.Value - 1 >= fromIndex &&
                        (x.InvoiceYear.Value * 12) + x.InvoiceMonth.Value - 1 <= toIndex)
            .ToListAsync(cancellationToken);

    public Task<List<FinancialMovement>> InvoicePurchasesAsync(Guid accountId, IReadOnlyCollection<Guid> cardIds, int fromIndex, int toIndex,
        CancellationToken cancellationToken)
    {
        var cards = cardIds.Select(Domain.PaymentMethods.ValueObjects.PaymentMethodId.Load).ToList();
        return Full(accountId)
            .Where(x => cards.Contains(x.PaymentMethodId) && x.InvoiceYear != null)
            .Where(x => (x.InvoiceYear!.Value * 12) + x.InvoiceMonth!.Value - 1 >= fromIndex &&
                        (x.InvoiceYear.Value * 12) + x.InvoiceMonth.Value - 1 <= toIndex)
            .OrderBy(x => x.Date)
            .ToListAsync(cancellationToken);
    }

    public Task<List<FinancialMovement>> RecentAsync(Guid accountId, int take, CancellationToken cancellationToken)
        => Full(accountId).OrderByDescending(x => x.CreatedAt).Take(take).ToListAsync(cancellationToken);

    public Task<List<CardInvoiceStatement>> StatementsAsync(Guid accountId, int fromIndex, int toIndex, CancellationToken cancellationToken)
        => context.Set<CardInvoiceStatement>().AsNoTracking()
            .Where(x => x.AccountId == accountId && (x.Year * 12) + x.Month - 1 >= fromIndex && (x.Year * 12) + x.Month - 1 <= toIndex)
            .ToListAsync(cancellationToken);

    public Task<CardInvoiceStatement?> StatementAsync(Guid accountId, Guid cardId, int year, int month, CancellationToken cancellationToken)
        => context.Set<CardInvoiceStatement>()
            .FirstOrDefaultAsync(x => x.AccountId == accountId && x.CardId == cardId && x.Year == year && x.Month == month, cancellationToken);

    public void AddStatement(CardInvoiceStatement statement) => context.Set<CardInvoiceStatement>().Add(statement);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}

public sealed class CardInvoiceStatementConfig : IEntityTypeConfiguration<CardInvoiceStatement>
{
    public void Configure(EntityTypeBuilder<CardInvoiceStatement> entity)
    {
        _ = entity.ToTable(nameof(CardInvoiceStatement), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        _ = entity.HasIndex(x => new { x.AccountId, x.CardId, x.Year, x.Month }).IsUnique();
    }
}
