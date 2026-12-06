using System.Reflection;
using Azure.Messaging.ServiceBus;
using Moq;

namespace Andor.Onboarding.ComponentTests.Consumers;

/// <summary>
/// Stands in for Azure Service Bus: hands a consumer a fake client whose processor never connects, delivers messages
/// straight to the consumer's handler and records how each one was settled (completed, abandoned, dead-lettered).
/// </summary>
internal sealed class ServiceBusHarness
{
    private readonly Mock<ServiceBusClient> _client = new();

    public ServiceBusHarness()
    {
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<string>())).Returns(Processor.Object);
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ServiceBusProcessorOptions>()))
            .Returns(Processor.Object);
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>())).Returns(Processor.Object);
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<ServiceBusProcessorOptions>()))
            .Returns(Processor.Object);

        Processor.Setup(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _processingStarted.TrySetResult())
            .Returns(Task.CompletedTask);
    }

    private readonly TaskCompletionSource _processingStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Mock<ServiceBusProcessor> Processor { get; } = new();

    public Mock<ServiceBusReceiver> Receiver { get; } = new();

    public ServiceBusClient Client => _client.Object;

    /// <summary>
    /// Waits until the consumer has started its processor. BackgroundService.StartAsync returns before ExecuteAsync runs,
    /// so a stop right after the start could cancel the consumer before it ever reaches the processor.
    /// </summary>
    public Task WaitForProcessingStartAsync(CancellationToken cancellationToken)
        => _processingStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

    public static BinaryData Json(object body) => BinaryData.FromObjectAsJson(body);

    /// <summary>Delivers one message to the consumer's message handler, as the Service Bus processor would.</summary>
    public async Task<ServiceBusReceivedMessage> DeliverAsync(object consumer, string? subject, BinaryData body,
        CancellationToken cancellationToken)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: body, subject: subject, deliveryCount: 1);
        var args = new ProcessMessageEventArgs(message, Receiver.Object, cancellationToken);

        var handler = consumer.GetType().GetMethod("ProcessMessageAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                      ?? throw new InvalidOperationException($"{consumer.GetType().Name} has no ProcessMessageAsync handler.");
        var running = handler.Invoke(consumer, [args]) as Task
                      ?? throw new InvalidOperationException("The handler does not return a Task.");
        await running;
        return message;
    }

    public void VerifyCompleted(ServiceBusReceivedMessage message, Times times)
        => Receiver.Verify(r => r.CompleteMessageAsync(message, It.IsAny<CancellationToken>()), times);

    public void VerifyAbandoned(ServiceBusReceivedMessage message, Times times)
        => Receiver.Verify(r => r.AbandonMessageAsync(message, It.IsAny<IDictionary<string, object>?>(), It.IsAny<CancellationToken>()), times);

    public void VerifyDeadLettered(ServiceBusReceivedMessage message, Times times)
        => Receiver.Verify(r => r.DeadLetterMessageAsync(message, It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), times);
}
