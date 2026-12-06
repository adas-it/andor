using System.Reflection;
using Azure.Messaging.ServiceBus;
using Moq;

namespace Andor.Communications.ComponentTests.Consumers;

/// <summary>
/// Stands in for Azure Service Bus: hands a consumer a fake client whose processor never connects, delivers messages
/// straight to the consumer's handler and records how each one was settled (completed, abandoned, dead-lettered).
/// </summary>
internal sealed class ServiceBusHarness
{
    private readonly Mock<ServiceBusClient> _client = new();
    private readonly TaskCompletionSource _processingStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ServiceBusHarness()
    {
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>())).Returns(Processor.Object);
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<string>())).Returns(Processor.Object);

        Processor.Setup(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _processingStarted.TrySetResult())
            .Returns(Task.CompletedTask);
    }

    public Mock<ServiceBusProcessor> Processor { get; } = new();

    public Mock<ServiceBusReceiver> Receiver { get; } = new();

    public ServiceBusClient Client => _client.Object;

    public void VerifyQueueProcessorCreated(string queue, Times times)
        => _client.Verify(c => c.CreateProcessor(queue), times);

    /// <summary>
    /// Waits until the consumer has started its processor. BackgroundService.StartAsync returns before ExecuteAsync runs,
    /// so a stop right after the start could cancel the consumer before it ever reaches the processor.
    /// </summary>
    public Task WaitForProcessingStartAsync(CancellationToken cancellationToken)
        => _processingStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

    /// <summary>Delivers one message to the consumer's message handler, as the Service Bus processor would.</summary>
    public async Task<ServiceBusReceivedMessage> DeliverAsync(object consumer, BinaryData body, CancellationToken cancellationToken)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: body, deliveryCount: 1);
        var args = new ProcessMessageEventArgs(message, Receiver.Object, cancellationToken);

        var handler = consumer.GetType().GetMethod("ProcessMessageAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                      ?? throw new InvalidOperationException($"{consumer.GetType().Name} has no ProcessMessageAsync handler.");
        var running = handler.Invoke(consumer, [args]) as Task
                      ?? throw new InvalidOperationException("The handler does not return a Task.");
        await running;
        return message;
    }

    /// <summary>Raises the processor's error event on the consumer, as the Service Bus processor would.</summary>
    public static async Task RaiseErrorAsync(object consumer, Exception exception, CancellationToken cancellationToken)
    {
        var args = new ProcessErrorEventArgs(exception, ServiceBusErrorSource.Receive, "namespace", "entity", cancellationToken);
        var handler = consumer.GetType().GetMethod("ProcessErrorAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                      ?? throw new InvalidOperationException($"{consumer.GetType().Name} has no ProcessErrorAsync handler.");
        await (Task)handler.Invoke(consumer, [args])!;
    }

    public void VerifyCompleted(ServiceBusReceivedMessage message, Times times)
        => Receiver.Verify(r => r.CompleteMessageAsync(message, It.IsAny<CancellationToken>()), times);

    public void VerifyAbandoned(ServiceBusReceivedMessage message, Times times)
        => Receiver.Verify(r => r.AbandonMessageAsync(message, It.IsAny<IDictionary<string, object>?>(), It.IsAny<CancellationToken>()), times);

    public void VerifyDeadLettered(ServiceBusReceivedMessage message, Times times)
        => Receiver.Verify(r => r.DeadLetterMessageAsync(message, It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), times);
}
