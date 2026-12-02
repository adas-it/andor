using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets.DomainEvents;
using Andor.Accounts.Domain.AnnualBudgets.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.AnnualBudgets;

/// <summary>The planned amounts of one subcategory for the 12 months of a year, as sent by the client.</summary>
public sealed record AnnualBudgetLineValues(SubCategoryId SubCategoryId, IReadOnlyList<decimal> Amounts);

/// <summary>
/// The yearly plan of an account: a planned amount per subcategory and month. Category and section totals are never
/// stored; they are sums of the lines. One per (account, year), replaced as a whole with optimistic concurrency on
/// <see cref="Version"/>.
/// </summary>
public class AnnualBudget : AggregateRoot<AnnualBudgetId>
{
    public const int Months = 12;

    /// <summary>How many years after the current one can be planned.</summary>
    public const int YearsAhead = 5;

    /// <summary>Largest amount of one month (fits decimal(18,2) with room for yearly sums).</summary>
    public const decimal MaxAmount = 9_999_999_999.99m;

    public AccountId AccountId { get; private set; }
    public int Year { get; private set; }

    /// <summary>0 while nothing was ever saved; incremented by every successful <see cref="Replace"/>.</summary>
    public int Version { get; private set; }

    public DateTime? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public IReadOnlyCollection<AnnualBudgetLine> Lines => [.. _lines];
    private readonly List<AnnualBudgetLine> _lines = [];

    protected AnnualBudget()
    {
    }

    /// <summary>
    /// A budget with nothing saved yet (version 0) for <paramref name="year"/>, which must be within
    /// <see cref="IsYearInRange"/>.
    /// </summary>
    public static (DomainResult, AnnualBudget?) New(AccountId accountId, int year, int? accountStartYear, int currentYear)
    {
        if (!IsYearInRange(year, accountStartYear, currentYear))
        {
            return (DomainResult.Failure(errors:
            [
                new(nameof(Year), AccountErrorMessages.AnnualBudgetYearOutOfRange, AccountErrorCode.AnnualBudgetYearOutOfRange)
            ]), null);
        }

        return (DomainResult.Success(), new AnnualBudget { AccountId = accountId, Year = year });
    }

    /// <summary>From the year before the account starts (or before the current year, without a start) to 5 years ahead.</summary>
    public static bool IsYearInRange(int year, int? accountStartYear, int currentYear)
        => year >= (accountStartYear ?? currentYear) - 1 && year <= currentYear + YearsAhead;

    /// <summary>
    /// Replaces every line of the year. <paramref name="accountSubCategories"/> are the subcategories the account can use
    /// now (custom ones and linked templates, not deleted). A line of a subcategory that is no longer usable (deleted)
    /// may be sent back only unchanged: it stays read-only until it is left out (zeroed), which removes it.
    /// Lines whose 12 amounts are zero are not kept.
    /// </summary>
    public DomainResult Replace(
        int expectedVersion,
        IReadOnlyList<AnnualBudgetLineValues> lines,
        IReadOnlySet<SubCategoryId> accountSubCategories,
        Guid userId)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(accountSubCategories);

        if (expectedVersion != Version)
        {
            AddNotification(nameof(Version), AccountErrorMessages.AnnualBudgetVersionConflict, AccountErrorCode.AnnualBudgetVersionConflict);
            return Validate();
        }

        var current = _lines.ToDictionary(x => x.SubCategoryId);
        var seen = new HashSet<SubCategoryId>();

        foreach (var line in lines)
        {
            if (!seen.Add(line.SubCategoryId))
            {
                AddNotification(nameof(Lines), AccountErrorMessages.AnnualBudgetDuplicateSubCategory, AccountErrorCode.AnnualBudgetDuplicateSubCategory);
                continue;
            }

            if (!AreValidAmounts(line.Amounts))
            {
                AddNotification(nameof(Lines), AccountErrorMessages.AnnualBudgetInvalidAmounts, AccountErrorCode.AnnualBudgetInvalidAmounts);
                continue;
            }

            if (accountSubCategories.Contains(line.SubCategoryId) || line.Amounts.All(x => x == 0))
            {
                continue;
            }

            // Not usable any more: only an untouched line that is already in the budget may stay.
            if (!current.TryGetValue(line.SubCategoryId, out var kept) || !kept.Amounts.SequenceEqual(line.Amounts))
            {
                AddNotification(nameof(Lines), AccountErrorMessages.AnnualBudgetSubCategoryNotInAccount, AccountErrorCode.AnnualBudgetSubCategoryNotInAccount);
            }
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        _lines.Clear();
        _lines.AddRange(lines
            .Where(x => x.Amounts.Any(a => a != 0))
            .Select(x => AnnualBudgetLine.New(Id, x.SubCategoryId, x.Amounts)));

        Version++;
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = userId;

        RaiseDomainEvent(AnnualBudgetSavedDomainEvent.FromAggregator(this, userId));

        return result;
    }

    private static bool AreValidAmounts(IReadOnlyList<decimal>? amounts)
        => amounts is { Count: Months } && amounts.All(x => x is >= 0 and <= MaxAmount && decimal.Round(x, 2) == x);
}
