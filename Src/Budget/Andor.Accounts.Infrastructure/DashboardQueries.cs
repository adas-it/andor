using System.Data.SqlTypes;
using System.Linq.Expressions;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure;

/// <summary>
/// The dashboard reads.
/// <para>
/// The blocks computed in memory read <see cref="DashboardMovement"/>: the movement columns they use, from one range of a
/// <c>FinancialMovement</c> index without any join (see <see cref="Config.FinancialMovementConfig"/>; with the joins of the
/// full entity the optimizer drove the read from the payment methods and read the whole account), then the payment
/// methods, subcategories and split lines of those movements by key. The soft-delete filters act as on the full entity
/// (<see cref="RecentAsync"/>'s shape): a movement whose payment method is deleted is not read, a deleted subcategory reads
/// as null and so does the category of a subcategory, and a split line whose subcategory or category is deleted is not read.
/// The order the full entity query gave (by id, as SQL Server sorts a uniqueidentifier) is applied in memory with
/// <see cref="SqlGuid"/>.
/// </para>
/// </summary>
public sealed class DashboardQueries(AccountsContext context) : IDashboardQueries
{
    private sealed record MovementRow(
        FinancialMovementId Id,
        DateTime Date,
        string Name,
        decimal Value,
        MovementType Type,
        MovementStatus Status,
        PaymentMethodId PaymentMethodId,
        SubCategoryId? SubCategoryId,
        int? InvoiceYear,
        int? InvoiceMonth,
        bool IsCashbackCredit,
        bool OffsetsExpense,
        decimal? PrincipalValue,
        TransferKind? TransferKind);

    private sealed record PaymentMethodRow(PaymentMethodId Id, PaymentMethodKind Kind, Name? Name);

    private sealed record CategoryRow(Name? Name, string? Avatar, string? Color);

    private sealed record SubCategoryRow(SubCategoryId Id, Name? Name, CategoryId CategoryId, CategoryRow? Category);

    private sealed record LineRow(Guid Id, FinancialMovementId MovementId, SubCategoryId SubCategoryId, decimal Value);

    /// <summary>The keys of one statement reading by key (well under SQL Server's 2,100 parameters).</summary>
    private const int Batch = 500;

    /// <summary>Only the movement columns the dashboard computes with.</summary>
    private static readonly Expression<Func<FinancialMovement, MovementRow>> Projection = x => new MovementRow(
        x.Id, x.Date, x.Name, x.Value, x.Type, x.Status, x.PaymentMethodId, x.SubCategoryId, x.InvoiceYear, x.InvoiceMonth,
        x.IsCashbackCredit, x.OffsetsExpense, x.PrincipalValue, x.TransferKind);

    private IQueryable<FinancialMovement> Movements(Guid accountId)
    {
        var account = AccountId.Load(accountId);
        return context.Set<FinancialMovement>().AsNoTracking().Where(x => x.AccountId == account && !x.IsDeleted);
    }

    private IQueryable<FinancialMovement> Full(Guid accountId)
        => Movements(accountId)
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .AsSplitQuery();

    public async Task<List<DashboardMovement>> BetweenAsync(Guid accountId, DateWindow first, DateWindow second,
        CancellationToken cancellationToken)
    {
        // one range of the (AccountId, Date) index per statement: the windows of a past month and of "upcoming" are months
        // apart (both ranges ORed in one statement did not seek); overlapping or touching windows are read as one
        var rows = new List<MovementRow>();
        foreach (var window in Windows(first, second))
        {
            rows.AddRange(await Movements(accountId)
                .Where(x => x.Date >= window.From && x.Date < window.To)
                .Select(Projection)
                .ToListAsync(cancellationToken));
        }

        return await ResolveAsync(rows.OrderBy(r => new SqlGuid(r.Id.Value)).ToList(), cancellationToken);
    }

    /// <summary>The windows to read: one when they overlap or touch, else both.</summary>
    private static IReadOnlyList<DateWindow> Windows(DateWindow first, DateWindow second)
    {
        if (first.From > second.To || second.From > first.To)
        {
            return [first, second];
        }

        var from = first.From < second.From ? first.From : second.From;
        var to = first.To > second.To ? first.To : second.To;
        return [new DateWindow(from, to)];
    }

    /// <summary>
    /// The realized balance before a date: income and transfers in (a card cash advance enters the balance), expenses out,
    /// except the card purchases (they leave it through their invoice payment).
    /// </summary>
    public async Task<decimal> BalanceBeforeAsync(Guid accountId, DateTime before, CancellationToken cancellationToken)
    {
        var realized = MovementStatus.Accomplished;
        var transfer = MovementType.Transfer;
        var rows = await Movements(accountId)
            .Where(x => x.Date < before && x.Status == realized)
            .Where(x => x.PaymentMethod != null && (x.PaymentMethod.Kind != PaymentMethodKind.Credit || x.Type == transfer))
            .GroupBy(x => new { x.Type, x.TransferKind })
            .Select(g => new { g.Key.Type, g.Key.TransferKind, Total = g.Sum(x => x.Value) })
            .ToListAsync(cancellationToken);
        return rows.Sum(r => TransferKindExtensions.SignedBalanceDelta(r.Type, r.TransferKind, r.Total));
    }

    public async Task<List<DashboardInvoicePayment>> InvoicePaymentsAsync(Guid accountId, IReadOnlyCollection<Guid> cardIds, int fromIndex, int toIndex,
        CancellationToken cancellationToken)
    {
        var cards = cardIds.Select(id => (PaymentMethodId?)PaymentMethodId.Load(id)).ToList();
        var (fromYear, toYear) = InvoiceYears(fromIndex, toIndex);
        var realized = MovementStatus.Accomplished;
        var rows = await Movements(accountId)
            .Where(x => cards.Contains(x.InvoiceCardId) && x.InvoiceYear >= fromYear && x.InvoiceYear <= toYear)
            .Where(x => x.InvoiceYear != null && x.InvoiceMonth != null &&
                        (x.InvoiceYear.Value * 12) + x.InvoiceMonth.Value - 1 >= fromIndex &&
                        (x.InvoiceYear.Value * 12) + x.InvoiceMonth.Value - 1 <= toIndex)
            .Where(x => x.Status == realized && x.PaymentMethod != null && x.PaymentMethod.Kind == PaymentMethodKind.InvoicePayment)
            .Select(x => new { x.Id, x.Date, x.Name, x.Value, x.InvoiceCardId, x.InvoiceYear, x.InvoiceMonth })
            .ToListAsync(cancellationToken);
        return rows
            .Where(r => r is { InvoiceCardId: not null, InvoiceYear: not null, InvoiceMonth: not null })
            .OrderBy(r => r.Date).ThenBy(r => new SqlGuid(r.Id.Value))
            .Select(r => new DashboardInvoicePayment(r.InvoiceCardId.GetValueOrDefault().Value, r.InvoiceYear.GetValueOrDefault(),
                r.InvoiceMonth.GetValueOrDefault(), r.Id.Value, r.Date, r.Name, r.Value))
            .ToList();
    }

    public Task<List<InvoiceCredit.Month>> InvoiceMonthsAsync(Guid accountId, Guid cardId, CancellationToken cancellationToken)
    {
        var account = AccountId.Load(accountId);
        return InvoiceSettlement.MonthsAsync(Movements(accountId),
            context.Set<CardInvoiceStatement>().AsNoTracking().Where(x => x.AccountId == accountId), PaymentMethodId.Load(cardId),
            cancellationToken);
    }

    public async Task<List<DashboardMovement>> InvoicePurchasesAsync(Guid accountId, IReadOnlyCollection<Guid> cardIds, int fromIndex, int toIndex,
        CancellationToken cancellationToken)
    {
        var cards = cardIds.Select(PaymentMethodId.Load).ToList();
        var (fromYear, toYear) = InvoiceYears(fromIndex, toIndex);
        var rows = await Movements(accountId)
            .Where(x => cards.Contains(x.PaymentMethodId) && x.InvoiceYear >= fromYear && x.InvoiceYear <= toYear)
            .Where(x => x.InvoiceYear != null && x.InvoiceMonth != null &&
                        (x.InvoiceYear.Value * 12) + x.InvoiceMonth.Value - 1 >= fromIndex &&
                        (x.InvoiceYear.Value * 12) + x.InvoiceMonth.Value - 1 <= toIndex)
            .Select(Projection)
            .ToListAsync(cancellationToken);
        return await ResolveAsync(rows.OrderBy(r => r.Date).ThenBy(r => new SqlGuid(r.Id.Value)).ToList(), cancellationToken);
    }

    /// <summary>
    /// The invoice years the month indexes span: a range on the invoice year is what lets the
    /// (AccountId, PaymentMethodId|InvoiceCardId, InvoiceYear, InvoiceMonth) indexes seek; the exact month index filter
    /// follows on the rows of those years.
    /// </summary>
    private static (int FromYear, int ToYear) InvoiceYears(int fromIndex, int toIndex)
        => (MonthIndex.From(fromIndex).Year, MonthIndex.From(toIndex).Year);

    /// <summary>Adds what the full entity loads through its navigations, read by key, keeping the order of the rows.</summary>
    private async Task<List<DashboardMovement>> ResolveAsync(List<MovementRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        // the query filter leaves the deleted payment methods out, and their movements with them (the full entity's inner join)
        var methods = (await InBatchesAsync(rows.Select(r => r.PaymentMethodId), ids => context.Set<PaymentMethod>().AsNoTracking()
                .Where(p => ids.Contains(p.Id))
                .Select(p => new PaymentMethodRow(p.Id, p.Kind, p.Name)), cancellationToken))
            .ToDictionary(p => p.Id);
        rows = rows.Where(r => methods.ContainsKey(r.PaymentMethodId)).ToList();

        // a movement has a subcategory or lines, never both: only the movements without a subcategory can have lines
        var lines = await InBatchesAsync(rows.Where(r => r.SubCategoryId is null).Select(r => r.Id), ids => context.Set<FinancialMovementLine>()
            .AsNoTracking()
            .Where(l => ids.Contains(l.FinancialMovementId))
            .Select(l => new LineRow(l.Id, l.FinancialMovementId, l.SubCategoryId, l.Value)), cancellationToken);

        var subCategoryIds = rows.Where(r => r.SubCategoryId is not null).Select(r => r.SubCategoryId.GetValueOrDefault())
            .Concat(lines.Select(l => l.SubCategoryId));
        var subCategories = (await InBatchesAsync(subCategoryIds, SubCategories, cancellationToken))
            .ToDictionary(s => s.Id, ToSubCategory);

        // a line needs its subcategory and its category (the full entity's inner joins)
        var linesByMovement = lines
            .Where(l => subCategories.TryGetValue(l.SubCategoryId, out var sub) && sub.Category is not null)
            .OrderBy(l => new SqlGuid(l.Id))
            .ToLookup(l => l.MovementId);

        return rows.Select(r =>
        {
            var method = methods[r.PaymentMethodId];
            var sub = r.SubCategoryId is { } id ? subCategories.GetValueOrDefault(id) : null;
            return new DashboardMovement(r.Id.Value, r.Date, r.Name, r.Value, r.Type, r.Status, r.PaymentMethodId.Value, method.Kind,
                method.Name?.Value, sub, r.InvoiceYear, r.InvoiceMonth,
                linesByMovement[r.Id].Select(l => new DashboardMovementLine(subCategories[l.SubCategoryId], l.Value)).ToList())
            {
                IsCashbackCredit = r.IsCashbackCredit,
                OffsetsExpense = r.OffsetsExpense,
                PrincipalValue = r.PrincipalValue,
                TransferKind = r.TransferKind,
            };
        }).ToList();
    }

    /// <summary>Not deleted subcategories, with their category when it is not deleted either (left join).</summary>
    private IQueryable<SubCategoryRow> SubCategories(SubCategoryId[] ids)
        => from s in context.Set<SubCategory>().AsNoTracking()
           where ids.Contains(s.Id)
           join c in context.Set<Category>().AsNoTracking() on s.CategoryId equals c.Id into categories
           from c in categories.DefaultIfEmpty()
           select new SubCategoryRow(s.Id, s.Name, s.CategoryId, c == null ? null : new CategoryRow(c.Name, c.Avatar, c.Color));

    private static DashboardSubCategory ToSubCategory(SubCategoryRow row)
        => new(row.Id.Value, row.Name?.Value, row.CategoryId.Value,
            row.Category is { } category ? new DashboardCategory(category.Name?.Value, category.Avatar, category.Color) : null);

    private static async Task<List<TRow>> InBatchesAsync<TKey, TRow>(IEnumerable<TKey> keys, Func<TKey[], IQueryable<TRow>> query,
        CancellationToken cancellationToken)
    {
        var result = new List<TRow>();
        foreach (var batch in keys.Distinct().Chunk(Batch))
        {
            result.AddRange(await query(batch).ToListAsync(cancellationToken));
        }

        return result;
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

    public async Task<decimal> NetInvestmentTransfersAsync(Guid accountId, int year, IReadOnlyCollection<int> lockedMonths, CancellationToken cancellationToken)
    {
        var start = new DateTime(year, 1, 1);
        var end = start.AddYears(1);
        var realized = MovementStatus.Accomplished;
        var transfer = MovementType.Transfer;
        var rows = await Movements(accountId)
            .Where(x => x.Date >= start && x.Date < end && x.Status == realized && x.Type == transfer
                && (x.TransferKind == TransferKind.InvestmentDeposit || x.TransferKind == TransferKind.InvestmentWithdrawal))
            .Select(x => new { x.Date.Month, x.TransferKind, x.Value })
            .ToListAsync(cancellationToken);

        decimal net = 0m;
        foreach (var r in rows)
        {
            if (lockedMonths.Contains(r.Month)) continue;
            net += r.TransferKind == TransferKind.InvestmentDeposit ? r.Value : -r.Value;
        }
        return net;
    }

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
