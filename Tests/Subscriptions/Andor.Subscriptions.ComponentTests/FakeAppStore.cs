using System.Collections.Concurrent;
using System.Text.Json;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>
/// Stand-in for an app store. Subscriptions are read from <see cref="Subscriptions"/> like the real ones are read from the
/// store; a notification is <c>{ "id", "token" }</c>, authenticated with <see cref="ValidAuthorization"/>.
/// </summary>
public sealed class FakeAppStore(BillingProvider provider) : IAppStore
{
    public const string ValidAuthorization = "Bearer valid";

    public BillingProvider Provider => provider;

    public bool IsConfigured { get; set; } = true;

    public ConcurrentDictionary<string, StoreSubscription> Subscriptions { get; } = new();

    public ConcurrentBag<string> Acknowledged { get; } = [];

    public Task<StoreSubscription?> GetSubscriptionAsync(string token, CancellationToken cancellationToken)
        => Task.FromResult(Subscriptions.GetValueOrDefault(token));

    public Task AcknowledgeAsync(StoreSubscription subscription, CancellationToken cancellationToken)
    {
        Acknowledged.Add(subscription.SubscriptionId);
        return Task.CompletedTask;
    }

    public Task<StoreNotification> ParseNotificationAsync(string payload, string? authorization, CancellationToken cancellationToken)
    {
        if (!payload.StartsWith('{'))
        {
            throw new InvalidWebhookException("Not JSON.");
        }

        using var json = JsonDocument.Parse(payload);
        return Task.FromResult(new StoreNotification(json.RootElement.GetProperty("id").GetString()!, "test",
            json.RootElement.GetProperty("token").GetString(), authorization == ValidAuthorization));
    }
}
