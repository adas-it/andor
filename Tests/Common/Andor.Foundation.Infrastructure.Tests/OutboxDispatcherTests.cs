using System.Net.Sockets;
using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure.Outbox;
using Azure.Messaging.ServiceBus;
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

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        public string Database { get; private set; } = Guid.NewGuid().ToString();
        public Mock<IMessageSenderInterface> Sender { get; } = new();
        public CapturingLogger<OutboxDispatcher> Logger { get; } = new();
        public OutboxDispatcher Dispatcher { get; }
        public OutboxSignal Signal { get; } = new();
        public ManualClock Clock { get; } = new();
        public OutboxCircuitBreaker Breaker { get; }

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
            Breaker = new OutboxCircuitBreaker(Clock);
            Dispatcher = new OutboxDispatcher(_services.GetRequiredService<IServiceScopeFactory>(), Signal, Breaker, Logger);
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
        stored.NextAttemptOn.Should().BeCloseTo(DateTimeOffset.UtcNow + OutboxDispatcher.RetryDelayAfter(1), TimeSpan.FromSeconds(10));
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
    public async Task AFailedMessage_WaitsForItsNextAttempt()
    {
        await using var rig = new Rig();
        var waiting = Pending(attempts: 1);
        waiting.NextAttemptOn = DateTimeOffset.UtcNow.AddHours(1);
        var due = Pending(attempts: 1, occurredOn: new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero));
        due.NextAttemptOn = DateTimeOffset.UtcNow.AddSeconds(-1);
        await rig.SeedAsync(waiting, due);

        await rig.RunUntilAsync(async r => (await r.ReadAsync()).Any(m => m.Id == due.Id && m.ProcessedOn is not null));

        (await rig.ReadAsync()).Single(m => m.Id == waiting.Id).ProcessedOn.Should().BeNull();
        rig.Sender.Verify(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 30)]
    [InlineData(3, 120)]
    [InlineData(9, 28800)]
    [InlineData(20, 28800)]
    public void TheWaitGrowsWithEachFailure(int attempts, int seconds)
        => OutboxDispatcher.RetryDelayAfter(attempts).Should().Be(TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task MoreThanABatch_IsDrainedWithoutWaitingForThePoll()
    {
        await using var rig = new Rig();
        await rig.SeedAsync(Enumerable.Range(0, 45).Select(_ => Pending()).ToArray());
        var started = DateTime.UtcNow;

        await rig.RunUntilAsync(AllHandledAsync);

        (DateTime.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(4), "the poll interval is 5 seconds");
    }

    [Fact]
    public async Task ASaveThatAddsMessages_WakesTheDispatcher_ThroughTheApplicationServices()
    {
        var token = TestContext.Current.CancellationToken;
        var signal = new OutboxSignal();
        var database = Guid.NewGuid().ToString();
        await using var services = new ServiceCollection()
            .AddSingleton(signal)
            .AddDbContext<SignalingContext>(options => options.UseInMemoryDatabase(database, Root))
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SignalingContext>();

        await context.SaveChangesAsync(token);
        (await signal.WaitAsync(TimeSpan.Zero, token)).Should().BeFalse("nothing was added to publish");

        context.OutboxMessages.AddRange(Pending(), Pending());
        await context.SaveChangesAsync(token);
        context.OutboxMessages.Add(Pending());
        await context.SaveChangesAsync(token);

        (await signal.WaitAsync(TimeSpan.Zero, token)).Should().BeTrue();
        (await signal.WaitAsync(TimeSpan.Zero, token)).Should().BeFalse("signals collapse into one cycle");
    }

    private sealed class SignalingContext(DbContextOptions<SignalingContext> options) : PrincipalContext(options)
    {
        protected override string OutboxSchema => "Test";
    }

    [Fact]
    public async Task ManySimultaneousSignals_BecomeASingleExtraCycle()
    {
        var token = TestContext.Current.CancellationToken;
        var signal = new OutboxSignal();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(signal.Notify, token)));

        (await signal.WaitAsync(TimeSpan.Zero, token)).Should().BeTrue();
        (await signal.WaitAsync(TimeSpan.FromMilliseconds(50), token)).Should().BeFalse();
    }

    [Fact]
    public async Task ASignal_PublishesBeforeTheNextPoll()
    {
        var database = Guid.NewGuid().ToString();
        var first = new OutboxContext(database);
        var cycles = 0;
        await using var rig = new Rig(() => [Interlocked.Increment(ref cycles) == 1 ? first : new OutboxContext(database)]);
        rig.UseDatabase(database);
        var token = TestContext.Current.CancellationToken;
        await rig.Dispatcher.StartAsync(token);
        try
        {
            while (!first.Disposed)
            {
                await Task.Delay(10, token);
            }

            await rig.SeedAsync(Pending());
            var signaled = DateTime.UtcNow;
            rig.Signal.Notify();
            while ((await rig.ReadAsync()).Single().ProcessedOn is null && DateTime.UtcNow - signaled < TimeSpan.FromSeconds(4))
            {
                await Task.Delay(10, token);
            }

            (await rig.ReadAsync()).Single().ProcessedOn.Should().NotBeNull("the signal does not wait for the 5 second poll");
        }
        finally
        {
            await rig.Dispatcher.StopAsync(token);
        }
    }

    private static void BrokerDown(Rig rig)
        => rig.Sender.Setup(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceBusException("unreachable", ServiceBusFailureReason.ServiceCommunicationProblem));

    [Fact]
    public async Task WhenTheBrokerCannotBeReached_TheCircuitOpensAndTheRestOfTheQueueIsNotTried()
    {
        await using var rig = new Rig();
        BrokerDown(rig);
        await rig.SeedAsync(Enumerable.Range(1, 5).Select(day => Pending(occurredOn: new DateTimeOffset(2024, 1, day, 0, 0, 0, TimeSpan.Zero))).ToArray());

        // The warning is logged before the batch is saved: wait for both, or stopping may cancel the save.
        await rig.RunUntilAsync(async r => r.Logger.Entries.Any(e => e.Level == LogLevel.Warning)
            && (await r.ReadAsync()).Any(m => m.Attempts > 0));

        rig.Breaker.IsOpen.Should().BeTrue();
        rig.Sender.Verify(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Exactly(OutboxCircuitBreaker.FailuresToOpen));
        var stored = await rig.ReadAsync();
        stored.Should().OnlyContain(m => m.ProcessedOn == null);
        stored.Select(m => m.Attempts).Should().Equal([1, 1, 0, 0, 0], "the failure that opens the circuit is not the message's fault");
    }

    [Fact]
    public async Task AfterTheOpenTime_OneSuccessfulMessageResumesTheQueue()
    {
        var token = TestContext.Current.CancellationToken;
        await using var rig = new Rig();
        for (var i = 0; i < OutboxCircuitBreaker.FailuresToOpen; i++)
        {
            rig.Breaker.ConnectionFailed();
        }

        await rig.SeedAsync(Pending(), Pending(), Pending());
        await rig.Dispatcher.StartAsync(token);
        try
        {
            await Task.Delay(100, token);
            rig.Sender.VerifyNoOtherCalls();

            rig.Clock.Advance(OutboxCircuitBreaker.OpenFor);
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (!(await rig.ReadAsync()).All(m => m.ProcessedOn is not null) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(50, token);
            }
        }
        finally
        {
            await rig.Dispatcher.StopAsync(token);
        }

        (await rig.ReadAsync()).Should().OnlyContain(m => m.ProcessedOn != null);
        rig.Logger.Entries.Select(e => e.Message).Should().Contain("The message broker is back: outbox publishing resumed.");
    }

    [Fact]
    public void TheCircuit_OpensAgainWhenTheProbeFails_AndClosesWhenItSucceeds()
    {
        var clock = new ManualClock();
        var breaker = new OutboxCircuitBreaker(clock);
        breaker.ConnectionFailed().Should().BeFalse();
        breaker.ConnectionFailed().Should().BeFalse();
        breaker.ConnectionFailed().Should().BeTrue();

        clock.Advance(OutboxCircuitBreaker.OpenFor);
        breaker.IsOpen.Should().BeFalse();
        breaker.IsProbing.Should().BeTrue();
        breaker.ConnectionFailed().Should().BeTrue();
        breaker.IsOpen.Should().BeTrue();

        clock.Advance(OutboxCircuitBreaker.OpenFor);
        breaker.Succeeded();
        breaker.IsProbing.Should().BeFalse();
        breaker.ConnectionFailed().Should().BeFalse("the count starts over");
    }

    [Fact]
    public void OnlyFailuresToReachTheBroker_CountForTheCircuit()
    {
        OutboxCircuitBreaker.IsConnectionFailure(new TimeoutException()).Should().BeTrue();
        OutboxCircuitBreaker.IsConnectionFailure(new TaskCanceledException()).Should().BeTrue();
        OutboxCircuitBreaker.IsConnectionFailure(new InvalidOperationException("x", new SocketException())).Should().BeTrue();
        OutboxCircuitBreaker.IsConnectionFailure(new ServiceBusException("busy", ServiceBusFailureReason.ServiceBusy)).Should().BeTrue();
        OutboxCircuitBreaker.IsConnectionFailure(new ServiceBusException("gone", ServiceBusFailureReason.MessagingEntityNotFound)).Should().BeFalse();
        OutboxCircuitBreaker.IsConnectionFailure(new InvalidOperationException("unknown type")).Should().BeFalse();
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
