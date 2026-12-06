using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace Andor.Foundation.Infrastructure.Tests;

public class OutboxDispatcherTests
{
    private static readonly InMemoryDatabaseRoot Root = new();

    private sealed record Ping(string Text);

    private sealed class OutboxContext(string database)
        : PrincipalContext(new DbContextOptionsBuilder<OutboxContext>().UseInMemoryDatabase(database, Root).Options)
    {
        protected override string OutboxSchema => "Test";

        public bool Disposed { get; private set; }

        public override ValueTask DisposeAsync()
        {
            Disposed = true;
            return base.DisposeAsync();
        }
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        public string Database { get; private set; } = Guid.NewGuid().ToString();
        public Mock<IMessageSenderInterface> Sender { get; } = new();
        public CapturingLogger<OutboxDispatcher> Logger { get; } = new();
        public OutboxDispatcher Dispatcher { get; }

        public Rig(Func<IReadOnlyCollection<PrincipalContext>>? contexts = null)
        {
            Sender.Setup(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            Sender.Setup(s => s.RoutedQueueSendAsync(It.IsAny<string>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            var provider = new Mock<IOutboxContextProvider>();
            provider.Setup(p => p.CreateContexts()).Returns(contexts ?? (() => [new OutboxContext(Database)]));
            _services = new ServiceCollection()
                .AddSingleton(provider.Object)
                .AddSingleton(Sender.Object)
                .BuildServiceProvider();
            Dispatcher = new OutboxDispatcher(_services.GetRequiredService<IServiceScopeFactory>(), Logger);
        }

        public void UseDatabase(string database) => Database = database;

        public async Task SeedAsync(params OutboxMessage[] messages)
        {
            await using var context = new OutboxContext(Database);
            context.OutboxMessages.AddRange(messages);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        public async Task<List<OutboxMessage>> ReadAsync()
        {
            await using var context = new OutboxContext(Database);
            return await context.OutboxMessages.AsNoTracking().OrderBy(m => m.OccurredOn).ToListAsync(TestContext.Current.CancellationToken);
        }

        /// <summary>Runs the first polling cycle and stops the dispatcher once <paramref name="done"/> holds.</summary>
        public async Task RunUntilAsync(Func<Rig, Task<bool>> done)
        {
            var token = TestContext.Current.CancellationToken;
            await Dispatcher.StartAsync(token);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                while (!await done(this))
                {
                    await Task.Delay(10, timeout.Token);
                }
            }
            finally
            {
                await Dispatcher.StopAsync(token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            Dispatcher.Dispose();
            await _services.DisposeAsync();
        }
    }

    private static OutboxMessage Pending(string content = """{"Text":"hello"}""", string? type = null, string? queue = null,
        int attempts = 0, DateTimeOffset? processedOn = null, DateTimeOffset? occurredOn = null)
        => new()
        {
            Type = type ?? typeof(Ping).AssemblyQualifiedName ?? string.Empty,
            Content = content,
            TargetQueue = queue,
            Attempts = attempts,
            ProcessedOn = processedOn,
            OccurredOn = occurredOn ?? new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };

    private static async Task<bool> AllHandledAsync(Rig rig)
        => (await rig.ReadAsync()).All(m => m.ProcessedOn is not null || m.Attempts > 0);

    [Fact]
    public async Task PendingMessage_IsPublishedToTheTopicAndMarkedProcessed()
    {
        await using var rig = new Rig();
        var message = Pending();
        await rig.SeedAsync(message);

        await rig.RunUntilAsync(AllHandledAsync);

        rig.Sender.Verify(s => s.PubSubSendAsync(
            It.Is<object>(o => o is Ping && ((Ping)o).Text == "hello"),
            message.Id.ToString("N"),
            It.IsAny<CancellationToken>()), Times.Once);
        var stored = (await rig.ReadAsync()).Should().ContainSingle().Subject;
        stored.ProcessedOn.Should().NotBeNull();
        stored.Error.Should().BeNull();
        stored.Attempts.Should().Be(0);
        rig.Logger.Entries.Select(e => e.Message).Should().Contain(["Outbox dispatcher started.", "Outbox dispatcher stopping."]);
    }

    [Fact]
    public async Task MessageWithATargetQueue_IsSentThroughTheRoutedQueue()
    {
        await using var rig = new Rig();
        var message = Pending(queue: "notifications");
        await rig.SeedAsync(message);

        await rig.RunUntilAsync(AllHandledAsync);

        rig.Sender.Verify(s => s.RoutedQueueSendAsync("notifications", It.IsAny<object>(), message.Id.ToString("N"),
            It.IsAny<CancellationToken>()), Times.Once);
        rig.Sender.Verify(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        (await rig.ReadAsync()).Single().ProcessedOn.Should().NotBeNull();
    }

    [Fact]
    public async Task WhenThePublishFails_TheAttemptAndErrorAreRecordedAndLogged()
    {
        await using var rig = new Rig();
        rig.Sender.Setup(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker down"));
        await rig.SeedAsync(Pending());

        await rig.RunUntilAsync(AllHandledAsync);

        var stored = (await rig.ReadAsync()).Single();
        stored.ProcessedOn.Should().BeNull();
        stored.Attempts.Should().Be(1);
        stored.Error.Should().Be("broker down");
        rig.Logger.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("(attempt 1)"));
    }

    [Fact]
    public async Task MessageOfAnUnknownType_IsRecordedAsAFailure()
    {
        await using var rig = new Rig();
        await rig.SeedAsync(Pending(type: "Does.Not.Exist, Nowhere"));

        await rig.RunUntilAsync(AllHandledAsync);

        var stored = (await rig.ReadAsync()).Single();
        stored.Attempts.Should().Be(1);
        stored.Error.Should().Contain("Could not resolve outbox message type");
        rig.Sender.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MessageWhoseContentIsJsonNull_IsRecordedAsAFailure()
    {
        await using var rig = new Rig();
        await rig.SeedAsync(Pending(content: "null"));

        await rig.RunUntilAsync(AllHandledAsync);

        (await rig.ReadAsync()).Single().Error.Should().Contain("Could not deserialize outbox message");
        rig.Sender.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessedMessagesAndMessagesOutOfAttempts_AreLeftAlone()
    {
        await using var rig = new Rig();
        var fresh = Pending(occurredOn: new DateTimeOffset(2024, 1, 3, 0, 0, 0, TimeSpan.Zero));
        await rig.SeedAsync(
            Pending(processedOn: new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Pending(attempts: 10, occurredOn: new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero)),
            fresh);

        await rig.RunUntilAsync(async r => (await r.ReadAsync()).Any(m => m.Id == fresh.Id && m.ProcessedOn is not null));

        rig.Sender.Verify(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        var stored = await rig.ReadAsync();
        stored.Single(m => m.Attempts == 10).ProcessedOn.Should().BeNull();
    }

    [Fact]
    public async Task NothingPending_PublishesNothing()
    {
        var database = Guid.NewGuid().ToString();
        var polled = new OutboxContext(database);
        await using var rig = new Rig(() => [polled]);
        rig.UseDatabase(database);
        await rig.SeedAsync(Pending(processedOn: new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)));

        await rig.RunUntilAsync(_ => Task.FromResult(polled.Disposed));

        rig.Sender.VerifyNoOtherCalls();
        (await rig.ReadAsync()).Single().Attempts.Should().Be(0);
    }

    [Fact]
    public async Task WhenAPollingCycleBlowsUp_ItIsLoggedAndTheDispatcherStillStopsCleanly()
    {
        await using var rig = new Rig(() => throw new InvalidOperationException("cannot reach the databases"));

        await rig.RunUntilAsync(r => Task.FromResult(r.Logger.Entries.Any(e => e.Level == LogLevel.Error)));

        var error = rig.Logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error).Subject;
        error.Message.Should().Be("Unexpected error during outbox dispatch cycle.");
        error.Exception.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Contain("cannot reach");
        rig.Logger.Entries.Select(e => e.Message).Should().Contain("Outbox dispatcher stopping.");
    }
}
