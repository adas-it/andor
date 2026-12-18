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
/// Single-responsibility Chat Service Bus consumers (movement changes, account deletion, realtime, notifications).
/// Service Bus is replaced by a client and processor that never connect; messages go straight to each consumer.
/// </summary>
public sealed class AccountsEventsConsumerTests
{
    private static readonly Type MovementConsumerType = typeof(ChatExtensions).Assembly.GetType("Andor.Chat.Binder.ChatMovementChangesConsumer")!;
    private static readonly Type AccountDeletedConsumerType = typeof(ChatExtensions).Assembly.GetType("Andor.Chat.Binder.ChatAccountDeletedConsumer")!;
    private static readonly Type RealtimeConsumerType = typeof(ChatExtensions).Assembly.GetType("Andor.Chat.Binder.ChatRealtimeConsumer")!;
    private static readonly Type NotificationsConsumerType = typeof(ChatExtensions).Assembly.GetType("Andor.Chat.Binder.ChatNotificationsConsumer")!;

    private readonly Mock<ServiceBusClient> _client = new();
    private readonly Mock<ServiceBusProcessor> _processor = new();
    private readonly Mock<ServiceBusReceiver> _receiver = new();
    private readonly Mock<IMovementChangedHandler> _handler = new();
    private readonly Mock<IChatDataEraser> _eraser = new();
    private readonly Mock<IChatRealtimeHandler> _realtime = new();
    private readonly Mock<IChatNotificationsHandler> _notifications = new();
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AccountsEventsConsumerTests()
    {
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<string>())).Returns(_processor.Object);
        _processor.Setup(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _started.TrySetResult())
            .Returns(Task.CompletedTask);
    }

    private BackgroundService BuildConsumer<TOptions>(Type consumerType, TOptions options)
        where TOptions : ChatSubscriptionOptions
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _handler.Object);
        services.AddScoped(_ => _eraser.Object);
        services.AddScoped(_ => _realtime.Object);
        services.AddScoped(_ => _notifications.Object);
        var scopeFactory = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var logger = Activator.CreateInstance(typeof(NullLogger<>).MakeGenericType(consumerType))!;
        return (BackgroundService)Activator.CreateInstance(consumerType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [_client.Object, Options.Create(options), scopeFactory, logger], null)!;
    }

    private BackgroundService Consumer(ChatAccountsSubscriptionOptions? options = null)
        => BuildConsumer(MovementConsumerType, options ?? new ChatAccountsSubscriptionOptions());

    private async Task<ServiceBusReceivedMessage> DeliverAsync(BackgroundService consumer, string? subject, BinaryData body)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: body, subject: subject, deliveryCount: 1);
        var args = new ProcessMessageEventArgs(message, _receiver.Object, TestContext.Current.CancellationToken);
        var method = consumer.GetType().BaseType!.GetMethod("ProcessAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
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

    [Fact]
    public async Task Account_deleted_consumer_only_erases_deleted_accounts_and_ignores_movement_events()
    {
        var accountId = Guid.NewGuid();
        var consumer = BuildConsumer(AccountDeletedConsumerType, new ChatAccountDeletedSubscriptionOptions());

        var m1 = await DeliverAsync(consumer, AccountDeletedMessage.Subject, BinaryData.FromObjectAsJson(new { Id = accountId }));
        var m2 = await DeliverAsync(consumer, "AccountFinancialMovementEditedDomainEvent", BinaryData.FromObjectAsJson(new { Id = accountId }));

        _eraser.Verify(e => e.EraseAsync(accountId, It.IsAny<CancellationToken>()), Times.Once);
        _handler.Verify(h => h.HandleAsync(It.IsAny<MovementChangedByOtherMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _receiver.Verify(r => r.CompleteMessageAsync(m1, It.IsAny<CancellationToken>()), Times.Once);
        _receiver.Verify(r => r.CompleteMessageAsync(m2, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Chat_realtime_consumer_forwards_subject_and_body_to_realtime_handler()
    {
        var consumer = BuildConsumer(RealtimeConsumerType, new ChatRealtimeSubscriptionOptions());
        var payload = BinaryData.FromString("""{"AccountId":"00000000-0000-0000-0000-000000000001"}""");

        var msg = await DeliverAsync(consumer, nameof(ChatMessageDeletedEvent), payload);
        var blank = await DeliverAsync(consumer, null, payload);

        _realtime.Verify(h => h.HandleAsync(nameof(ChatMessageDeletedEvent), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _receiver.Verify(r => r.CompleteMessageAsync(msg, It.IsAny<CancellationToken>()), Times.Once);
        _receiver.Verify(r => r.CompleteMessageAsync(blank, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Chat_notifications_consumer_forwards_subject_and_body_to_notifications_handler()
    {
        var consumer = BuildConsumer(NotificationsConsumerType, new ChatNotificationsSubscriptionOptions());
        var payload = BinaryData.FromString("""{"AccountId":"00000000-0000-0000-0000-000000000001"}""");

        var msg = await DeliverAsync(consumer, nameof(ChatMessagePostedEvent), payload);
        var blank = await DeliverAsync(consumer, "", payload);

        _notifications.Verify(h => h.HandleAsync(nameof(ChatMessagePostedEvent), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _receiver.Verify(r => r.CompleteMessageAsync(msg, It.IsAny<CancellationToken>()), Times.Once);
        _receiver.Verify(r => r.CompleteMessageAsync(blank, It.IsAny<CancellationToken>()), Times.Once);
    }
}
