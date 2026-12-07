using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Foundation.Infrastructure.Outbox;

public static class OutboxIoc
{
    /// <summary>The relay of the module's Outbox, the signal that wakes it after a save and its circuit breaker.</summary>
    public static IServiceCollection AddOutboxDispatcher(this IServiceCollection services)
    {
        services.TryAddSingleton<OutboxSignal>();
        services.TryAddSingleton(_ => new OutboxCircuitBreaker());
        _ = services.AddHostedService<OutboxDispatcher>();
        return services;
    }
}
