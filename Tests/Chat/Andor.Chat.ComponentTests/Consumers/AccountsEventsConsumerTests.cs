using System.Reflection;
using Andor.Chat.Application;
using Andor.Chat.Binder;
using Andor.Chat.Contracts;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Chat.ComponentTests.Consumers;

/// <summary>
/// The Accounts topic consumer of the chat. Service Bus is replaced by a client and processor that never connect;
/// messages go straight to the consumer's handler and the handler's work is read from the settlement.
/// </summary>
public sealed class AccountsEventsConsumerTests
{
    private static readonly Type ConsumerType = typeof(ChatExtensions).Assembly.GetType("Andor.Chat.Binder.AccountsEventsConsumer")!;

    private readonly Mock<ServiceBusClient> _client = new();
    private readonly Mock<ServiceBusProcessor> _processor = new();
    private readonly Mock<ServiceBusReceiver> _receiver = new();
    private readonly Mock<IMovementChangedHandler> _handler = new();
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AccountsEventsConsumerTests()
    {
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<string>())).Returns(_processor.Object);
        _processor.Setup(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _started.TrySetResult())
            .Returns(Task.CompletedTask);
    }

    private BackgroundService Consumer(ChatAccountsSubscriptionOptions? options = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _handler.Object);
        var scopeFactory = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var logger = Activator.CreateInstance(typeof(NullLogger<>).MakeGenericType(ConsumerType))!;
        return (BackgroundService)Activator.CreateInstance(ConsumerType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [_client.Object, Options.Create(options ?? new ChatAccountsSubscriptionOptions()), scopeFactory, logger], null)!;
    }

    private async Task<ServiceBusReceivedMessage> DeliverAsync(BackgroundService consumer, string? subject, BinaryData body)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: body, subject: subject, deliveryCount: 1);
        var args = new ProcessMessageEventArgs(message, _receiver.Object, TestContext.Current.CancellationToken);
        var method = ConsumerType.GetMethod("ProcessAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)method.Invoke(consumer, [args])!;
        return message;
    }

    [Fact]
    public async Task Movement_changed_message_goes_to_the_handler_and_is_completed()
    {
        var account = Guid.NewGuid();
        var editor = Guid.NewGuid();
        var creator = Guid.NewGuid();
        var movement = Guid.NewGuid();
        MovementChangedByOtherMessage? handled = null;
        _handler.Setup(h => h.HandleAsync(It.IsAny<MovementChangedByOtherMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MovementChangedByOtherMessage, CancellationToken>((m, _) => handled = m)
            .Returns(Task.CompletedTask);
        var body = BinaryData.FromObjectAsJson(new
        {
            Id = account, UserId = editor, FinancialMovementId = movement, MovementName = "Jantar", CreatorUserId = creator,
            DirectChange = true,
            MovementHistory = new
            {
                Action = 2,
                Diffs = new[] { new ChatChangeOutput("category", "Alimentacao", "Lazer"), new ChatChangeOutput("name", "Jantar", "Almoco") },
            },
        });

        var message = await DeliverAsync(Consumer(), "AccountFinancialMovementEditedDomainEvent", body);

        handled.Should().NotBeNull();
        handled!.Id.Should().Be(account);
        handled.UserId.Should().Be(editor);
        handled.MovementId.Should().Be(movement);
        handled.MovementName.Should().Be("Jantar");
        handled.CreatorUserId.Should().Be(creator);
        handled.Changes.Should().ContainSingle().Which.Field.Should().Be("category");
        _receiver.Verify(r => r.CompleteMessageAsync(message, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("SomethingElseDomainEvent")]
    [InlineData(null)]
    public async Task Other_subjects_are_completed_and_ignored(string? subject)
    {
        var message = await DeliverAsync(Consumer(), subject, BinaryData.FromObjectAsJson(new { Id = Guid.NewGuid() }));

        _handler.Verify(h => h.HandleAsync(It.IsAny<MovementChangedByOtherMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _receiver.Verify(r => r.CompleteMessageAsync(message, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("", "chat-movement-changes")]
    [InlineData("andor-accounts-events", " ")]
    public async Task Without_a_configured_subscription_the_consumer_stays_idle(string topic, string subscription)
    {
        var consumer = Consumer(new ChatAccountsSubscriptionOptions { TopicName = topic, SubscriptionName = subscription });

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await consumer.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _client.Verify(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Configured_consumer_starts_the_processor_on_the_subscription_and_stops_it_on_shutdown()
    {
        var consumer = Consumer(new ChatAccountsSubscriptionOptions { TopicName = "topic-x", SubscriptionName = "sub-y" });

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _client.Verify(c => c.CreateProcessor("topic-x", "sub-y"), Times.Once);
        _processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
        _processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
