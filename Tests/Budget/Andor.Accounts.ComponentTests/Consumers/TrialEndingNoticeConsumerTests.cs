using Andor.Accounts.Service.Consumers;
using Andor.Foundation.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

public sealed class TrialEndingNoticeConsumerTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();
    private readonly Mock<IMessageSenderInterface> _sender = new();

    public TrialEndingNoticeConsumerTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IMessageSenderInterface>();
        _ = services.AddSingleton(_sender.Object);
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private TrialEndingNoticeConsumer NewConsumer()
        => new(_bus.Client,
            Options.Create(new TrialEndingNoticeSubscriptionOptions { TopicName = "andor-subscriptions-events", SubscriptionName = "accounts-trial-ending-notice" }),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TrialEndingNoticeConsumer>.Instance);

    [Fact]
    public async Task TrialWillEndEvent_EnqueuesRequestNotificationAndCompletes()
    {
        var owner = Guid.NewGuid();
        var endsAt = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        TrialEndingNotice? sent = null;
        string? messageId = null;
        _sender.Setup(x => x.QueueSendAsync("RequestNotification", It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, object, string, CancellationToken>((_, data, id, _) =>
            {
                sent = (TrialEndingNotice)data;
                messageId = id;
            })
            .Returns(Task.CompletedTask);

        var msg = await _bus.DeliverAsync(NewConsumer(), "SubscriptionTrialWillEnd",
            ServiceBusHarness.Json(new TrialWillEndMessage(owner, "plus", endsAt)),
            TestContext.Current.CancellationToken);

        Assert.NotNull(sent);
        Assert.Equal("subscription-trial-ending", sent.Type);
        Assert.Equal(owner, sent.UserId);
        Assert.Equal("15/06/2026", sent.Values["<date>"]);
        Assert.StartsWith("trial-ending-", messageId);
        _bus.VerifyCompleted(msg, Times.Once());
    }

    [Fact]
    public async Task NonTrialEvent_IsCompletedAndIgnored()
    {
        var msg = await _bus.DeliverAsync(NewConsumer(), "SubscriptionChanged", ServiceBusHarness.Json(new { }),
            TestContext.Current.CancellationToken);

        _sender.VerifyNoOtherCalls();
        _bus.VerifyCompleted(msg, Times.Once());
    }

    [Fact]
    public async Task WhenQueueSendFails_MessageIsAbandoned()
    {
        _sender.Setup(x => x.QueueSendAsync("RequestNotification", It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("bus down"));

        var msg = await _bus.DeliverAsync(NewConsumer(), "SubscriptionTrialWillEnd",
            ServiceBusHarness.Json(new TrialWillEndMessage(Guid.NewGuid(), "plus", DateTime.UtcNow.AddDays(3))),
            TestContext.Current.CancellationToken);

        _bus.VerifyAbandoned(msg, Times.Once());
        _bus.VerifyCompleted(msg, Times.Never());
    }

    [Fact]
    public void MissingSubscriptionSettings_ThrowsOnStartup()
    {
        Assert.Throws<InvalidOperationException>(() => new TrialEndingNoticeConsumer(
            _bus.Client,
            Options.Create(new TrialEndingNoticeSubscriptionOptions()),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TrialEndingNoticeConsumer>.Instance));
    }

    [Fact]
    public async Task StartingAndStopping_RunsTheProcessor()
    {
        var consumer = NewConsumer();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _bus.WaitForProcessingStartAsync(TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
    }
}
