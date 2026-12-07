using System.Globalization;

namespace Andor.Accounts.Service.Consumers;

/// <summary>The fields Accounts reads from Subscriptions' <c>SubscriptionTrialWillEnd</c>.</summary>
public sealed record TrialWillEndMessage(Guid BillingOwnerId, string? PlanCode, DateTime TrialEndsAt);

/// <summary>The "your trial is ending" request, in the shape of Communications' <c>RequestNotificationInput</c>.</summary>
public sealed record TrialEndingNotice(string Type, Guid UserId, Dictionary<string, string> Values, string IdempotencyKey,
    string Trigger, List<string> Channels)
{
    public static TrialEndingNotice For(TrialWillEndMessage trial) => new(
        "subscription-trial-ending",
        trial.BillingOwnerId,
        new Dictionary<string, string> { ["<date>"] = trial.TrialEndsAt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) },
        $"trial-ending:{trial.BillingOwnerId:N}:{trial.TrialEndsAt:yyyyMMdd}",
        "accounts.trial-ending",
        ["in_app", "email"]);
}
