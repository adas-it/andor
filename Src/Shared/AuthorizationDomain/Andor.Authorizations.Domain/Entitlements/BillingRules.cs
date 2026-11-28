namespace Andor.Authorizations.Domain.Entitlements;

/// <summary>
/// When a subscription's plan applies (ADR-0010). Shared so the Subscriptions module and every module that keeps a copy
/// of subscription state (Budget, Goals, Tasks, ...) decide the same way.
/// </summary>
public static class BillingRules
{
    /// <summary>
    /// How long after the period end the plan still applies, so a renewal reported late by the billing provider does
    /// not downgrade a paying user.
    /// </summary>
    public static readonly TimeSpan RenewalGrace = TimeSpan.FromDays(3);

    private static readonly HashSet<string> RunningStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Active", "Trialing", "PastDue",
    };

    /// <summary>True while a subscription with this <paramref name="status"/> and period end gives its plan.</summary>
    public static bool IsRunning(string? status, DateTime? currentPeriodEnd, DateTime utcNow)
        => status is not null
           && RunningStatuses.Contains(status)
           && (currentPeriodEnd is null || utcNow < currentPeriodEnd.Value + RenewalGrace);
}
