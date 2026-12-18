using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Andor.Identity.Infrastructure.Consumers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.Identity.Tests;

public sealed class IdentityAuditConsumerTests
{
    [Fact]
    public async Task Consumer_persists_published_events_and_results_asynchronously_preserving_occurred_at()
    {
        var clock = AccountFixture.Clock();
        var dbName = $"audit-consumer-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IIdentityDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<AuditTrail>();
        await using var provider = services.BuildServiceProvider();

        var publisher = new ChannelAuditEventPublisher(clock);
        var consumer = new IdentityAuditConsumer(
            publisher,
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<IdentityAuditConsumer>.Instance);

        var firstTime = clock.Now.UtcDateTime;
        await publisher.PublishAsync(
            new AuditRecord(AuditCategories.Authentication, AuditActions.SignInSucceeded, AuditOutcomes.Success, Details: "first"),
            TestContext.Current.CancellationToken);

        clock.Advance(TimeSpan.FromMinutes(3));
        var secondTime = clock.Now.UtcDateTime;
        var denied = new AccountResult(AccountOutcome.Forbidden, [AccountErrors.GroupManagementForbidden]);
        await publisher.PublishResultAsync(
            AuditCategories.Group, AuditActions.GroupMemberAdded, denied, Guid.NewGuid(),
            AuditTargets.User, Guid.NewGuid().ToString("D"), "bob", "group=Admin",
            TestContext.Current.CancellationToken);

        publisher.Complete();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await consumer.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        await using var verifyScope = provider.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await db.AuditEntries.OrderBy(e => e.OccurredAt).ToListAsync(TestContext.Current.CancellationToken);

        entries.Should().HaveCount(2);
        entries[0].Action.Should().Be(AuditActions.SignInSucceeded);
        entries[0].Outcome.Should().Be(AuditOutcomes.Success);
        entries[0].OccurredAt.Should().Be(firstTime);

        entries[1].Action.Should().Be(AuditActions.GroupMemberAdded);
        entries[1].Outcome.Should().Be(AuditOutcomes.Denied);
        entries[1].OccurredAt.Should().Be(secondTime);
        entries[1].Details.Should().Contain(AccountErrors.GroupManagementForbidden);
    }

    [Fact]
    public async Task Consumer_isolates_failures_and_continues_processing_subsequent_events()
    {
        var clock = AccountFixture.Clock();
        var dbName = $"audit-consumer-err-{Guid.NewGuid():N}";
        var throwOnce = true;

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IIdentityDbContext>(sp =>
        {
            if (throwOnce)
            {
                throwOnce = false;
                throw new InvalidOperationException("Simulated transient scope failure");
            }

            return sp.GetRequiredService<AppDbContext>();
        });
        services.AddScoped<AuditTrail>();
        await using var provider = services.BuildServiceProvider();

        var publisher = new ChannelAuditEventPublisher(clock);
        var consumer = new IdentityAuditConsumer(
            publisher,
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<IdentityAuditConsumer>.Instance);

        await publisher.PublishAsync(new AuditRecord(AuditCategories.Account, AuditActions.UserCreated, AuditOutcomes.Success, Details: "fails"), TestContext.Current.CancellationToken);
        await publisher.PublishAsync(new AuditRecord(AuditCategories.Account, AuditActions.UserEnabled, AuditOutcomes.Success, Details: "succeeds"), TestContext.Current.CancellationToken);
        publisher.Complete();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await consumer.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        await using var verifyScope = provider.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entry = await db.AuditEntries.SingleAsync(TestContext.Current.CancellationToken);
        entry.Action.Should().Be(AuditActions.UserEnabled);
        entry.Details.Should().Be("succeeds");
    }
}
