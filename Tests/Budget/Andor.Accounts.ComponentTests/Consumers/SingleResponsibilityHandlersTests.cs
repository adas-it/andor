using System.Text.Json;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.History;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Service.Consumers;
using Andor.Foundation.Application;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

public sealed class SingleResponsibilityHandlersTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private IServiceScopeFactory Scopes => _factory.Services.GetRequiredService<IServiceScopeFactory>();

    [Fact]
    public async Task AutoRealizedMovementNoticesHandler_SendsNoticesOnlyForAutoRealizedEvent()
    {
        var accountId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var today = new DateOnly(2026, 5, 10);

        var audiences = new Mock<INoticeAudienceQuery>();
        audiences.Setup(x => x.AudienceAsync(accountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NoticeAudience("Casa", [memberId]));
        var queries = new Mock<IPlannedMovementQueries>();
        queries.Setup(x => x.CurrencyAsync(accountId, It.IsAny<CancellationToken>())).ReturnsAsync("BRL");
        var sent = new List<AccountNoticeDomainEvent>();
        var sender = new Mock<IMessageSenderInterface>();
        sender.Setup(x => x.RoutedQueueSendAsync(AccountNoticeDomainEvent.Queue, It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, object, string, CancellationToken>((_, data, _, _) => sent.Add((AccountNoticeDomainEvent)data))
            .Returns(Task.CompletedTask);

        var handler = new AutoRealizedMovementNoticesHandler(new PlannedMovementNotices(audiences.Object, queries.Object, sender.Object));

        var payload = new AccountMovementsAutoRealizedDomainEvent
        {
            Id = accountId,
            Today = today,
            Realized = [new AutoRealizedMovementItem(movementId, "Internet", 120m, new DateTime(2026, 5, 10, 12, 0, 0, DateTimeKind.Utc))],
        };

        await handler.HandleAsync(nameof(AccountMovementsAutoRealizedDomainEvent), JsonSerializer.Serialize(payload),
            TestContext.Current.CancellationToken);
        await handler.HandleAsync("OtherEvent", JsonSerializer.Serialize(payload), TestContext.Current.CancellationToken);
        await handler.HandleAsync(nameof(AccountMovementsAutoRealizedDomainEvent),
            JsonSerializer.Serialize(new AccountMovementsAutoRealizedDomainEvent { Id = accountId, Today = today, Realized = [] }),
            TestContext.Current.CancellationToken);

        var notice = Assert.Single(sent);
        Assert.Equal(PlannedMovementNotices.AutoRealizedType, notice.Type);
        Assert.Equal(memberId, notice.UserId);
        Assert.Contains("Internet", notice.Values["<list>"]);
        Assert.Equal(accountId.ToString(), notice.Values["<account_id>"]);
        Assert.Equal(movementId.ToString(), notice.Values["<movement_ids>"]);
    }

    [Fact]
    public async Task ImportedRecurrencesHandler_GeneratesOnlyWhenHasRecurrencesIsTrue()
    {
        var accountId = Guid.NewGuid();
        var recurrences = new Mock<IRecurringMovementsService>();
        recurrences.Setup(x => x.GenerateAsync(AccountId.Load(accountId), It.IsAny<CancellationToken>())).ReturnsAsync(3);
        var handler = new ImportedRecurrencesHandler(recurrences.Object);

        var withRecurrences = new AccountFinancialMovementsImportedDomainEvent
        {
            Id = accountId,
            BatchId = Guid.NewGuid(),
            Count = 2,
            HasRecurrences = true,
        };
        var withoutRecurrences = withRecurrences with { HasRecurrences = false };

        await handler.HandleAsync(nameof(AccountFinancialMovementsImportedDomainEvent), JsonSerializer.Serialize(withRecurrences),
            TestContext.Current.CancellationToken);
        await handler.HandleAsync(nameof(AccountFinancialMovementsImportedDomainEvent), JsonSerializer.Serialize(withoutRecurrences),
            TestContext.Current.CancellationToken);
        await handler.HandleAsync("OtherEvent", JsonSerializer.Serialize(withRecurrences), TestContext.Current.CancellationToken);

        recurrences.Verify(x => x.GenerateAsync(AccountId.Load(accountId), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task ReceiptAttachmentRealizer_SendsCommandOnlyForReceipts_AndLogsFailures()
    {
        var accountId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        RealizeMovementByReceiptCommand? captured = null;
        var commands = new Mock<IFinancialMovementCommandsService>();
        commands.Setup(x => x.RunAttachmentAsync(It.IsAny<ICommands<AccountId>>()))
            .Callback<ICommands<AccountId>>(c => captured = c as RealizeMovementByReceiptCommand)
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success());

        var handler = new ReceiptAttachmentRealizer(commands.Object, NullLogger<ReceiptAttachmentRealizer>.Instance);
        var receipt = new AccountMovementAttachmentAddedDomainEvent
        {
            Id = accountId,
            FinancialMovementId = movementId,
            UserId = userId,
            AttachmentKind = (int)AttachmentKind.Receipt,
            FileName = "recibo.pdf",
        };
        var invoice = receipt with { AttachmentKind = (int)AttachmentKind.Invoice };

        await handler.HandleAsync(nameof(AccountMovementAttachmentAddedDomainEvent), JsonSerializer.Serialize(receipt),
            TestContext.Current.CancellationToken);
        await handler.HandleAsync(nameof(AccountMovementAttachmentAddedDomainEvent), JsonSerializer.Serialize(invoice),
            TestContext.Current.CancellationToken);
        await handler.HandleAsync("OtherEvent", JsonSerializer.Serialize(receipt), TestContext.Current.CancellationToken);

        Assert.NotNull(captured);
        Assert.Equal(accountId, captured.Id.Value);
        Assert.Equal(movementId, captured.FinancialMovementId.Value);
        Assert.Equal("recibo.pdf", captured.FileName);
        commands.Verify(x => x.RunAttachmentAsync(It.IsAny<ICommands<AccountId>>()), Times.Once());

        // Failure path logs without throwing
        var failing = new Mock<IFinancialMovementCommandsService>();
        failing.Setup(x => x.RunAttachmentAsync(It.IsAny<ICommands<AccountId>>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Failure([new ErrorModel(1, "failed")]));
        var failingHandler = new ReceiptAttachmentRealizer(failing.Object, NullLogger<ReceiptAttachmentRealizer>.Instance);
        await failingHandler.HandleAsync(nameof(AccountMovementAttachmentAddedDomainEvent), JsonSerializer.Serialize(receipt),
            TestContext.Current.CancellationToken);
        failing.Verify(x => x.RunAttachmentAsync(It.IsAny<ICommands<AccountId>>()), Times.Once());
    }

    [Fact]
    public async Task UpgradeRequestNoticesHandler_SendsNotificationToBillingOwner()
    {
        var accountId = Guid.NewGuid();
        var billingOwnerId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        AccountNoticeDomainEvent? sent = null;
        string? messageId = null;

        var sender = new Mock<IMessageSenderInterface>();
        sender.Setup(x => x.RoutedQueueSendAsync(AccountUpgradeRequestedDomainEvent.Queue, It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, object, string, CancellationToken>((_, data, id, _) =>
            {
                sent = (AccountNoticeDomainEvent)data;
                messageId = id;
            })
            .Returns(Task.CompletedTask);

        var handler = new UpgradeRequestNoticesHandler(sender.Object);
        var domainEvent = new AccountUpgradeRequestedDomainEvent
        {
            Id = accountId,
            UserId = billingOwnerId,
            RequestId = requestId,
            RequestedBy = Guid.NewGuid(),
            RequesterName = "Maria",
            Reason = "ai_limit",
            PlanCode = "pro",
            AccountName = "Casa",
        };

        await handler.HandleAsync(nameof(AccountUpgradeRequestedDomainEvent), JsonSerializer.Serialize(domainEvent),
            TestContext.Current.CancellationToken);
        await handler.HandleAsync("OtherEvent", JsonSerializer.Serialize(domainEvent), TestContext.Current.CancellationToken);
        await handler.HandleAsync(nameof(AccountUpgradeRequestedDomainEvent),
            JsonSerializer.Serialize(domainEvent with { UserId = Guid.Empty }), TestContext.Current.CancellationToken);

        Assert.NotNull(sent);
        Assert.Equal(billingOwnerId, sent.UserId);
        Assert.Equal(AccountUpgradeRequestedDomainEvent.NotificationType, sent.Type);
        Assert.Equal("Maria", sent.Values["<requester>"]);
        Assert.Equal("ai_limit", sent.Values["<reason>"]);
        Assert.Equal("pro", sent.Values["<plan>"]);
        Assert.Equal("Casa", sent.Values["<account>"]);
        Assert.Equal($"upgrade-request:{requestId:N}", messageId);
    }

    [Fact]
    public async Task NewAccountEventConsumers_WireSubscriptionsAndCompleteMessages()
    {
        var bus1 = new ServiceBusHarness();
        var bus2 = new ServiceBusHarness();
        var bus3 = new ServiceBusHarness();
        var bus4 = new ServiceBusHarness();

        var autoRealized = new AutoRealizedMovementNoticesConsumer(bus1.Client,
            Options.Create(new AutoRealizedNoticesSubscriptionOptions { TopicName = "topic", SubscriptionName = "sub1" }),
            Scopes, NullLogger<AutoRealizedMovementNoticesConsumer>.Instance);
        var imported = new ImportedRecurrencesConsumer(bus2.Client,
            Options.Create(new ImportedRecurrencesSubscriptionOptions { TopicName = "topic", SubscriptionName = "sub2" }),
            Scopes, NullLogger<ImportedRecurrencesConsumer>.Instance);
        var receipt = new ReceiptAttachmentRealizerConsumer(bus3.Client,
            Options.Create(new ReceiptRealizerSubscriptionOptions { TopicName = "topic", SubscriptionName = "sub3" }),
            Scopes, NullLogger<ReceiptAttachmentRealizerConsumer>.Instance);
        var upgrade = new UpgradeRequestNoticesConsumer(bus4.Client,
            Options.Create(new UpgradeRequestNoticesSubscriptionOptions { TopicName = "topic", SubscriptionName = "sub4" }),
            Scopes, NullLogger<UpgradeRequestNoticesConsumer>.Instance);

        var m1 = await bus1.DeliverAsync(autoRealized, "Other", ServiceBusHarness.Json(new { }), TestContext.Current.CancellationToken);
        var m2 = await bus2.DeliverAsync(imported, "Other", ServiceBusHarness.Json(new { }), TestContext.Current.CancellationToken);
        var m3 = await bus3.DeliverAsync(receipt, "Other", ServiceBusHarness.Json(new { }), TestContext.Current.CancellationToken);
        var m4 = await bus4.DeliverAsync(upgrade, "Other", ServiceBusHarness.Json(new { }), TestContext.Current.CancellationToken);

        bus1.VerifyCompleted(m1, Times.Once());
        bus2.VerifyCompleted(m2, Times.Once());
        bus3.VerifyCompleted(m3, Times.Once());
        bus4.VerifyCompleted(m4, Times.Once());
    }
}
