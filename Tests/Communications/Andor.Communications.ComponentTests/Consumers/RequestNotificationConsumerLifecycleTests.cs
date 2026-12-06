using Andor.Communications.Service.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Communications.ComponentTests.Consumers;

/// <summary>Starting, stopping and switching off the "request-notification" consumer, and how its errors are reported.</summary>
public sealed class RequestNotificationConsumerLifecycleTests(CommunicationsApiFactory factory)
    : IClassFixture<CommunicationsApiFactory>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private readonly ServiceBusHarness _bus = new();

    private RequestNotificationConsumer NewConsumer(string queue, ILogger<RequestNotificationConsumer>? logger = null) => new(
        _bus.Client,
        Options.Create(new RequestNotificationQueueOptions { QueueName = queue }),
        factory.Services.GetRequiredService<IServiceScopeFactory>(),
        logger ?? NullLogger<RequestNotificationConsumer>.Instance);

    [Fact]
    public async Task Start_BeginsProcessingTheConfiguredQueue_AndStopStopsIt()
    {
        using var consumer = NewConsumer("request-notification-test");

        await consumer.StartAsync(Ct);
        await _bus.WaitForProcessingStartAsync(Ct);
        await consumer.StopAsync(Ct);

        _bus.VerifyQueueProcessorCreated("request-notification-test", Times.Once());
        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WithAnEmptyQueueName_TheConsumerIsOffAndNeverTouchesServiceBus()
    {
        using var consumer = NewConsumer(" ");

        await consumer.StartAsync(Ct);
        await consumer.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await consumer.StopAsync(Ct);

        _bus.VerifyQueueProcessorCreated(" ", Times.Never());
        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessorErrors_AreLogged()
    {
        var logger = new Mock<ILogger<RequestNotificationConsumer>>();
        using var consumer = NewConsumer("request-notification-test", logger.Object);
        var failure = new InvalidOperationException("broker down");

        await ServiceBusHarness.RaiseErrorAsync(consumer, failure, Ct);

        logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), failure,
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}
