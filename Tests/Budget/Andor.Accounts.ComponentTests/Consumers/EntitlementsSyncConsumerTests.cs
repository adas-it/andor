using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Service.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

public sealed class EntitlementsSyncConsumerTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();
    private readonly Mock<IEntitlementsProjection> _projection = new();

    public EntitlementsSyncConsumerTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IEntitlementsProjection>();
        _ = services.AddSingleton(_projection.Object);
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private EntitlementsSyncConsumer NewConsumer()
        => new(_bus.Client,
            Options.Create(new EntitlementsSyncSubscriptionOptions { TopicName = "andor-subscriptions-events", SubscriptionName = "accounts" }),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<EntitlementsSyncConsumer>.Instance);

    [Fact]
    public async Task APlanCatalogChange_ReplacesThePlansWithTheirFeaturesAndLimits()
    {
        IReadOnlyList<PlanSnapshotInput>? applied = null;
        var version = 0;
        _ = _projection.Setup(p => p.ApplyPlanCatalogAsync(It.IsAny<int>(), It.IsAny<IReadOnlyList<PlanSnapshotInput>>(), It.IsAny<CancellationToken>()))
            .Callback<int, IReadOnlyList<PlanSnapshotInput>, CancellationToken>((v, plans, _) => { version = v; applied = plans; })
            .Returns(Task.CompletedTask);
        var body = new PlanCatalogChangedMessage(7,
        [
            new("free", "Free", true, new() { ["reports.export"] = false }, new() { ["budgets.max"] = 1, ["history.months"] = null }),
            new("plus", "Plus", false, null, null),
        ]);

        var message = await _bus.DeliverAsync(NewConsumer(), "PlanCatalogChanged", ServiceBusHarness.Json(body),
            TestContext.Current.CancellationToken);

        Assert.Equal(7, version);
        Assert.NotNull(applied);
        Assert.Equal(["free", "plus"], applied.Select(p => p.Code).ToArray());
        var free = applied[0];
        Assert.True(free.IsDefault);
        Assert.False(free.Features["reports.export"]);
        Assert.Equal(1, free.Limits["budgets.max"]);
        Assert.Null(free.Limits["history.months"]);
        Assert.Empty(applied[1].Features);
        Assert.Empty(applied[1].Limits);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task ACatalogWithoutPlans_IsAppliedAsEmpty()
    {
        IReadOnlyList<PlanSnapshotInput>? applied = null;
        _ = _projection.Setup(p => p.ApplyPlanCatalogAsync(It.IsAny<int>(), It.IsAny<IReadOnlyList<PlanSnapshotInput>>(), It.IsAny<CancellationToken>()))
            .Callback<int, IReadOnlyList<PlanSnapshotInput>, CancellationToken>((_, plans, _) => applied = plans)
            .Returns(Task.CompletedTask);

        _ = await _bus.DeliverAsync(NewConsumer(), "PlanCatalogChanged", ServiceBusHarness.Json(new PlanCatalogChangedMessage(1, null)),
            TestContext.Current.CancellationToken);

        Assert.NotNull(applied);
        Assert.Empty(applied);
    }

    [Fact]
    public async Task ASubscriptionChange_IsAppliedToTheBillingOwner()
    {
        var owner = Guid.NewGuid();
        var periodEnd = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        var eventDate = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
        _ = _projection.Setup(p => p.ApplySubscriptionAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var message = await _bus.DeliverAsync(NewConsumer(), "SubscriptionChanged",
            ServiceBusHarness.Json(new SubscriptionChangedMessage(owner, "plus", "active", periodEnd, eventDate)),
            TestContext.Current.CancellationToken);

        _projection.Verify(p => p.ApplySubscriptionAsync(owner, "plus", "active", periodEnd, eventDate, It.IsAny<CancellationToken>()), Times.Once());
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task AnUnknownSubject_IsCompletedAndIgnored()
    {
        var message = await _bus.DeliverAsync(NewConsumer(), "SomethingElse", ServiceBusHarness.Json(new { }),
            TestContext.Current.CancellationToken);

        _projection.VerifyNoOtherCalls();
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task WhenTheProjectionFails_TheMessageIsAbandonedForARetry()
    {
        _ = _projection.Setup(p => p.ApplySubscriptionAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));

        var message = await _bus.DeliverAsync(NewConsumer(), "SubscriptionChanged",
            ServiceBusHarness.Json(new SubscriptionChangedMessage(Guid.NewGuid(), "plus", "active", null, DateTime.UtcNow)),
            TestContext.Current.CancellationToken);

        _bus.VerifyAbandoned(message, Times.Once());
        _bus.VerifyCompleted(message, Times.Never());
    }

    [Fact]
    public void MissingSubscriptionSettings_StopTheServiceFromStarting()
    {
        var create = () => new EntitlementsSyncConsumer(_bus.Client, Options.Create(new EntitlementsSyncSubscriptionOptions()),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<EntitlementsSyncConsumer>.Instance);

        _ = Assert.Throws<InvalidOperationException>(create);
    }

    [Fact]
    public async Task StartingAndStoppingTheService_DrivesTheProcessor()
    {
        var consumer = NewConsumer();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _bus.WaitForProcessingStartAsync(TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
    }
}
