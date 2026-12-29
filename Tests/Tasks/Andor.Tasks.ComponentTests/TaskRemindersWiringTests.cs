using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Andor.Foundation.Application;
using Andor.Tasks.Application;
using Andor.Tasks.Binder;
using Andor.Tasks.Infrastructure;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Tasks.ComponentTests;

/// <summary>The edges of the reminders: the call to Accounts, the queue, the event of a member who left and the job.</summary>
public sealed class TaskRemindersWiringTests
{
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static AccountsGateway Gateway(Func<HttpRequestMessage, HttpResponseMessage> answer)
        => new(new HttpClient(new Handler(answer)) { BaseAddress = new Uri("https://local/") }, new HttpContextAccessor());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Accounts_SaysWhoIsAMember(bool isMember)
    {
        string? path = null;
        var gateway = Gateway(request =>
        {
            path = request.RequestUri!.AbsolutePath;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { data = new { isMember } }) };
        });

        (await gateway.IsMemberAsync(AccountId, UserId, Token)).Should().Be(isMember);
        path.Should().Be($"/v1/account/{AccountId}/planning/members/{UserId}");
    }

    [Fact]
    public async Task WithoutAnAnswerFromAccounts_NobodyIsAMember()
    {
        (await Gateway(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)).IsMemberAsync(AccountId, UserId, Token)).Should().BeFalse();
        (await Gateway(_ => throw new HttpRequestException("down")).IsMemberAsync(AccountId, UserId, Token)).Should().BeFalse();
    }

    [Fact]
    public async Task TheNotice_GoesToTheQueueOfCommunications_WithItsIdempotencyKey()
    {
        var bus = new Mock<IMessageSenderInterface>();
        var notice = new TaskReminderNotice("task-reminder", UserId, [], "key-1");

        await new ServiceBusTaskReminderSender(bus.Object).SendAsync(notice, Token);

        bus.Verify(b => b.RoutedQueueSendAsync("request-notification", notice, "key-1", Token), Times.Once);
    }

    [Fact]
    public async Task WhenAMemberLeaves_TheTasksOfWhoLeftAreReleased_NotOfWhoRemovedThem()
    {
        var tasks = new Mock<ITasksService>();

        await DeliverAsync(tasks.Object, new { Id = AccountId, UserId = Guid.NewGuid(), AccountHistory = new { RefId = UserId } });

        tasks.Verify(t => t.OnMemberRemovedAsync(AccountId, UserId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AMemberEventWithoutThePerson_IsIgnored()
    {
        var tasks = new Mock<ITasksService>();

        await DeliverAsync(tasks.Object, new { Id = AccountId });

        tasks.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TheJob_RunsEveryMinute_AndSurvivesAFailure()
    {
        var clock = new ManualTime();
        var runs = new SemaphoreSlim(0);
        var count = 0;
        var runner = new Mock<ITaskRemindersRunner>();
        runner.Setup(r => r.RunAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            runs.Release();
            return ++count == 1 ? throw new InvalidOperationException("database down") : Task.FromResult(0);
        });
        await using var services = new ServiceCollection().AddSingleton(runner.Object).BuildServiceProvider();
        var type = typeof(TasksExtensions).Assembly.GetType("Andor.Tasks.Binder.TaskRemindersJob")!;
        var log = Activator.CreateInstance(typeof(NullLogger<>).MakeGenericType(type))!;
        using var job = (BackgroundService)Activator.CreateInstance(type, services.GetRequiredService<IServiceScopeFactory>(), clock, log)!;

        await job.StartAsync(Token);
        for (var run = 0; run < 2; run++)
        {
            (await clock.Created.Task.WaitAsync(TimeSpan.FromSeconds(10), Token)).Period.Should().Be(TimeSpan.FromMinutes(1));
            clock.Tick();
            (await runs.WaitAsync(TimeSpan.FromSeconds(10), Token)).Should().BeTrue();
        }

        await job.StopAsync(Token);
        count.Should().Be(2);
        job.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
    }

    private static async Task DeliverAsync(ITasksService tasks, object body)
    {
        await using var services = new ServiceCollection().AddSingleton(tasks).BuildServiceProvider();
        var type = typeof(TasksExtensions).Assembly.GetType("Andor.Tasks.Binder.TasksAccountDeletedConsumer")!;
        var log = Activator.CreateInstance(typeof(NullLogger<>).MakeGenericType(type))!;
        var consumer = Activator.CreateInstance(type, services, Options.Create(new TasksAccountDeletedSubscriptionOptions()),
            services.GetRequiredService<IServiceScopeFactory>(), log)!;
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(BinaryData.FromObjectAsJson(body), subject: "AccountMemberRemovedDomainEvent");
        var args = new ProcessMessageEventArgs(message, new Mock<ServiceBusReceiver>().Object, Token);
        await (Task)type.GetMethod("ProcessAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(consumer, [args])!;
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }

    /// <summary>A clock whose only timer fires when told to.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private TimerCallback? _callback;
        private object? _state;

        public TaskCompletionSource<(TimeSpan Period, bool Set)> Created { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Tick() => _callback!(_state);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            (_callback, _state) = (callback, state);
            Created.TrySetResult((period, true));
            return Mock.Of<ITimer>();
        }
    }
}
