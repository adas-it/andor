using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Subscriptions.Infrastructure.Billing;

/// <summary>The billing provider's customer of a user. One per user and provider; never reassigned.</summary>
public sealed class BillingCustomer
{
    public Guid UserId { get; set; }

    public string Provider { get; set; } = "stripe";

    public string CustomerId { get; set; } = "";

    public DateTime CreatedAt { get; set; }

    /// <summary>When the free trial was requested; the trial is offered once per user.</summary>
    public DateTime? TrialStartedAt { get; set; }
}

/// <summary>A webhook event already handled; its id makes redeliveries no-ops.</summary>
public sealed class ProcessedProviderEvent
{
    public string EventId { get; set; } = "";

    public string Type { get; set; } = "";

    public string Outcome { get; set; } = "";

    public DateTime ProcessedAt { get; set; }
}

public sealed class BillingStore(SubscriptionsContext context, TimeProvider clock) : IBillingStore
{
    public Task<string?> GetCustomerIdAsync(Guid userId, CancellationToken cancellationToken)
        => context.BillingCustomers.AsNoTracking().Where(x => x.UserId == userId).Select(x => x.CustomerId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Guid?> FindUserByCustomerAsync(string customerId, CancellationToken cancellationToken)
        => await context.BillingCustomers.AsNoTracking().Where(x => x.CustomerId == customerId).Select(x => (Guid?)x.UserId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<string> SaveCustomerAsync(Guid userId, string customerId, CancellationToken cancellationToken)
    {
        if (await GetCustomerIdAsync(userId, cancellationToken) is { } existing)
        {
            return existing;
        }

        var row = new BillingCustomer { UserId = userId, CustomerId = customerId, CreatedAt = clock.GetUtcNow().UtcDateTime };
        context.BillingCustomers.Add(row);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return customerId;
        }
        catch (DbUpdateException)
        {
            // Saved concurrently by another request: keep the first one.
            context.Entry(row).State = EntityState.Detached;
            return await GetCustomerIdAsync(userId, cancellationToken) ?? customerId;
        }
    }

    public Task<bool> HasUsedTrialAsync(Guid userId, CancellationToken cancellationToken)
        => context.BillingCustomers.AsNoTracking().AnyAsync(x => x.UserId == userId && x.TrialStartedAt != null, cancellationToken);

    public async Task MarkTrialStartedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await context.BillingCustomers.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (row is null || row.TrialStartedAt is not null)
        {
            return;
        }

        row.TrialStartedAt = clock.GetUtcNow().UtcDateTime;
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task<bool> IsProcessedAsync(string eventId, CancellationToken cancellationToken)
        => context.ProcessedProviderEvents.AsNoTracking().AnyAsync(x => x.EventId == eventId, cancellationToken);

    public async Task MarkProcessedAsync(string eventId, string type, string outcome, CancellationToken cancellationToken)
    {
        var row = new ProcessedProviderEvent
        {
            EventId = eventId,
            Type = type.Length > 128 ? type[..128] : type,
            Outcome = outcome,
            ProcessedAt = clock.GetUtcNow().UtcDateTime,
        };
        context.ProcessedProviderEvents.Add(row);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The same event delivered twice at once: the other delivery recorded it.
            context.Entry(row).State = EntityState.Detached;
        }
    }
}

public class BillingCustomerConfig : IEntityTypeConfiguration<BillingCustomer>
{
    public void Configure(EntityTypeBuilder<BillingCustomer> entity)
    {
        _ = entity.ToTable(nameof(BillingCustomer), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => x.UserId);
        _ = entity.Property(x => x.Provider).HasMaxLength(32).IsRequired();
        _ = entity.Property(x => x.CustomerId).HasMaxLength(128).IsRequired();
        _ = entity.HasIndex(x => x.CustomerId).IsUnique();
    }
}

public class ProcessedProviderEventConfig : IEntityTypeConfiguration<ProcessedProviderEvent>
{
    public void Configure(EntityTypeBuilder<ProcessedProviderEvent> entity)
    {
        _ = entity.ToTable(nameof(ProcessedProviderEvent), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => x.EventId);
        _ = entity.Property(x => x.EventId).HasMaxLength(128);
        _ = entity.Property(x => x.Type).HasMaxLength(128).IsRequired();
        _ = entity.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
        _ = entity.HasIndex(x => x.ProcessedAt);
    }
}
