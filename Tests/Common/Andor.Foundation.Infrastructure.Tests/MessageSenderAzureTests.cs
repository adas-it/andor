using System.Text.Json;
using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure.Messaging;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;

namespace Andor.Foundation.Infrastructure.Tests;

public class MessageSenderAzureTests
{
    private const string FakeConnection = "Endpoint=sb://fake.servicebus.windows.net/;SharedAccessKeyName=fake;SharedAccessKey=ZmFrZQ==";

    private sealed record Ping(string Text);

    /// <summary>Wires the real registration on top of a mocked client: no connection is ever opened.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;

        public Dictionary<string, Mock<ServiceBusSender>> Senders { get; } = [];
        public List<ServiceBusMessage> Sent { get; } = [];
        public IMessageSenderInterface Sender { get; }

        public Harness(Dictionary<string, string?> settings, Exception? sendFailure = null)
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            var client = new Mock<ServiceBusClient>();
            client.Setup(c => c.CreateSender(It.IsAny<string>())).Returns((string name) =>
            {
                var sender = new Mock<ServiceBusSender>();
                sender.SetupGet(s => s.EntityPath).Returns(name);
                sender.Setup(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()))
                    .Returns((ServiceBusMessage message, CancellationToken _) =>
                    {
                        if (sendFailure is not null)
                        {
                            return Task.FromException(sendFailure);
                        }

                        Sent.Add(message);
                        return Task.CompletedTask;
                    });
                Senders[name] = sender;
                return sender.Object;
            });

            var services = new ServiceCollection().AddLogging();
            services.WithAzureServiceBusMessaging(configuration);
            services.AddSingleton(client.Object);
            _provider = services.BuildServiceProvider();
            _scope = _provider.CreateAsyncScope();
            Sender = _scope.ServiceProvider.GetRequiredService<IMessageSenderInterface>();
        }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
        }
    }

    private static Dictionary<string, string?> Settings(string? queue = null, params string[] namedQueues)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ServiceBus:TopicName"] = "events",
            ["ServiceBus:ConnectionString"] = FakeConnection,
            ["ServiceBus:QueueName"] = queue,
        };
        foreach (var name in namedQueues)
        {
            settings[$"ServiceBus:Queues:{name}:QueueName"] = $"{name}-queue";
        }

        return settings;
    }

    [Fact]
    public async Task PubSubSendAsync_PublishesTheJsonPayloadToTheTopic()
    {
        await using var harness = new Harness(Settings());

        await harness.Sender.PubSubSendAsync(new Ping("hello"), "msg-1", TestContext.Current.CancellationToken);

        harness.Senders.Should().ContainKey("events");
        var message = harness.Sent.Should().ContainSingle().Subject;
        message.MessageId.Should().Be("msg-1");
        message.Subject.Should().Be(nameof(Ping));
        message.ContentType.Should().Be("application/json");
        message.ApplicationProperties["MessageType"].Should().Be(typeof(Ping).FullName);
        JsonSerializer.Deserialize<Ping>(message.Body.ToArray()).Should().Be(new Ping("hello"));
    }

    [Fact]
    public async Task QueueSendAsync_WithoutAConfiguredQueue_Throws()
    {
        await using var harness = new Harness(Settings());

        var act = () => harness.Sender.QueueSendAsync(new Ping("x"), "id", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*QueueName*");
        harness.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task QueueSendAsync_SendsToTheDefaultQueue()
    {
        await using var harness = new Harness(Settings("default-queue"));

        await harness.Sender.QueueSendAsync(new Ping("x"), "id", TestContext.Current.CancellationToken);

        harness.Senders["default-queue"].Verify(s => s.SendMessageAsync(
            It.Is<ServiceBusMessage>(m => m.MessageId == "id"), It.IsAny<CancellationToken>()), Times.Once);
        harness.Senders["events"].Verify(s => s.SendMessageAsync(
            It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task QueueSendAsync_WithAKey_SendsToTheNamedQueue()
    {
        await using var harness = new Harness(Settings("default-queue", "reports"));

        await harness.Sender.QueueSendAsync("reports", new Ping("x"), "id", TestContext.Current.CancellationToken);

        harness.Sent.Should().ContainSingle();
        harness.Senders["reports-queue"].Verify(s => s.SendMessageAsync(
            It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task QueueSendAsync_WithAnUnknownKey_Throws()
    {
        await using var harness = new Harness(Settings("default-queue"));

        var act = () => harness.Sender.QueueSendAsync("missing", new Ping("x"), "id", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*ServiceBus:Queues:missing*");
    }

    [Fact]
    public async Task RoutedQueueSendAsync_PrefersTheNamedQueue()
    {
        await using var harness = new Harness(Settings("default-queue", "reports"));

        await harness.Sender.RoutedQueueSendAsync("reports", new Ping("x"), "id", TestContext.Current.CancellationToken);

        harness.Senders["reports-queue"].Verify(s => s.SendMessageAsync(
            It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        harness.Senders["default-queue"].Verify(s => s.SendMessageAsync(
            It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RoutedQueueSendAsync_FallsBackToTheDefaultQueue()
    {
        await using var harness = new Harness(Settings("default-queue"));

        await harness.Sender.RoutedQueueSendAsync("unknown", new Ping("x"), "id", TestContext.Current.CancellationToken);

        harness.Senders["default-queue"].Verify(s => s.SendMessageAsync(
            It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RoutedQueueSendAsync_WithNeitherQueue_Throws()
    {
        await using var harness = new Harness(Settings());

        var act = () => harness.Sender.RoutedQueueSendAsync("unknown", new Ping("x"), "id", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*unknown*QueueName is empty*");
    }

    [Fact]
    public async Task Send_WithABlankMessageId_Throws()
    {
        await using var harness = new Harness(Settings());

        var act = () => harness.Sender.PubSubSendAsync(new Ping("x"), " ", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ArgumentException>();
        harness.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Send_WhenTheBrokerFails_RethrowsTheServiceBusException()
    {
        var failure = new ServiceBusException("busy", ServiceBusFailureReason.ServiceBusy);
        await using var harness = new Harness(Settings(), failure);

        var act = () => harness.Sender.PubSubSendAsync(new Ping("x"), "id", TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ServiceBusException>()).Which.Should().BeSameAs(failure);
    }

    [Fact]
    public async Task Registration_WithoutATopicName_FailsValidationOnFirstUse()
    {
        var settings = Settings();
        settings["ServiceBus:TopicName"] = "";
        var act = () =>
        {
            var harness = new Harness(settings);
            return harness.DisposeAsync().AsTask();
        };

        await act.Should().ThrowAsync<Exception>().WithMessage("*TopicName*");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Registration_WithANamespaceAndNoConnectionString_CreatesAManagedIdentityClient(string environment)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceBus:TopicName"] = "events",
            ["ServiceBus:FullyQualifiedNamespace"] = "fake-namespace.servicebus.windows.net",
        }).Build();
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton(Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environment))
            .WithAzureServiceBusMessaging(configuration)
            .BuildServiceProvider();

        var client = provider.GetRequiredService<ServiceBusClient>();

        client.FullyQualifiedNamespace.Should().Be("fake-namespace.servicebus.windows.net");
    }
}
