using Andor.Authorizations.Application;
using Andor.Authorizations.Domain.Entitlements;

namespace Andor.Accounts.Application.Entitlements;

/// <summary>
/// The months the plan lets the account see (spec avisos-limite §1d, plano-uso §2.1): the current month plus the
/// <c>history.months − 1</c> before it. Older months are <b>locked</b>: kept, never deleted, but reads return no values
/// and writes are refused. Unlimited (or plans not received yet) = nothing locked.
/// </summary>
public sealed record HistoryWindow(int? LimitMonths, int FirstYear, int FirstMonth)
{
    public static HistoryWindow Unlimited { get; } = new(null, 1, 1);

    public bool IsUnlimited => LimitMonths is null;

    /// <summary>Months as <c>year * 12 + (month − 1)</c>, to compare and subtract.</summary>
    private static int Index(int year, int month) => (year * 12) + (month - 1);

    public static HistoryWindow Of(long? limitMonths, DateOnly today)
    {
        if (limitMonths is null)
        {
            return Unlimited;
        }

        var months = (int)Math.Max(1, limitMonths.Value);
        var first = Index(today.Year, today.Month) - (months - 1);
        return new HistoryWindow(months, first / 12, (first % 12) + 1);
    }

    public bool IsLocked(int year, int month) => !IsUnlimited && Index(year, month) < Index(FirstYear, FirstMonth);

    public bool IsLocked(DateTime date) => IsLocked(date.Year, date.Month);

    /// <summary>The months of <paramref name="year"/> (1–12) out of the window.</summary>
    public IReadOnlyList<int> LockedMonths(int year) => [.. Enumerable.Range(1, 12).Where(m => IsLocked(year, m))];

    /// <summary>"2025-11": the oldest month the plan shows; null when unlimited.</summary>
    public string? OldestVisible => IsUnlimited ? null : $"{FirstYear:D4}-{FirstMonth:D2}";

    /// <summary>Months with data older than the window (from the oldest movement), for "{n} meses ocultos".</summary>
    public int HiddenMonths(DateTime? oldestMovement)
        => IsUnlimited || oldestMovement is not { } oldest
            ? 0
            : Math.Max(0, Index(FirstYear, FirstMonth) - Index(oldest.Year, oldest.Month));
}

public interface IHistoryWindowService
{
    /// <summary>The window of an account, by the plan of its billing owner.</summary>
    Task<HistoryWindow> ForBillingOwnerAsync(Guid billingOwnerId, CancellationToken cancellationToken);
}

public sealed class HistoryWindowService(IEntitlementService entitlements) : IHistoryWindowService
{
    public async Task<HistoryWindow> ForBillingOwnerAsync(Guid billingOwnerId, CancellationToken cancellationToken)
    {
        var limit = (await entitlements.GetForBillingOwnerAsync(billingOwnerId, cancellationToken))
            .EnforceableLimit(EntitlementCatalog.Limits.HistoryMonths);
        return limit is null ? HistoryWindow.Unlimited : HistoryWindow.Of(limit.Max, DateOnly.FromDateTime(DateTime.UtcNow));
    }
}
