using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Domain.Messages;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Moq;

namespace Andor.Communications.ComponentTests.Application;

/// <summary>The in-app and push channels write to the recipient's inbox unless a real provider is configured.</summary>
public class ChannelSendersTests
{
    private readonly Mock<ICommandsMessageRepository> _inbox = new();
    private readonly Mock<IPushProvider> _provider = new();
    private readonly List<Message> _saved = [];

    public ChannelSendersTests()
    {
        _inbox.Setup(r => r.PersistAsync(It.IsAny<Message>(), It.IsAny<CancellationToken>()))
            .Callback<Message, CancellationToken>((m, _) => _saved.Add(m))
            .Returns(Task.CompletedTask);
    }

    private static ChannelMessage MessageFor(RecipientId? recipient, string subject = "Title", string body = "Body",
        IReadOnlyDictionary<string, string>? values = null)
        => new(Guid.NewGuid(), "account_invite", recipient, "ana@example.com", subject, body, values);

    [Fact]
    public async Task InApp_StoresTheMessageInTheRecipientInbox_WithTheValuesWithoutBrackets()
    {
        var recipient = RecipientId.New();

        var result = await new InAppChannelSender(_inbox.Object).SendAsync(
            MessageFor(recipient, values: new Dictionary<string, string> { ["<invite_id>"] = "42" }),
            TestContext.Current.CancellationToken);

        var saved = Assert.Single(_saved);
        Assert.Equal(ChannelSendOutcome.Sent, result.Outcome);
        Assert.Equal(recipient, saved.RecipientId);
        Assert.Equal("account_invite", saved.Type);
        Assert.Equal("""{"invite_id":"42"}""", saved.Data);
    }

    [Fact]
    public async Task InApp_WithoutARegisteredRecipient_IsSkipped()
    {
        var result = await new InAppChannelSender(_inbox.Object).SendAsync(MessageFor(null), TestContext.Current.CancellationToken);

        Assert.Equal(ChannelSendOutcome.Skipped, result.Outcome);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task InApp_WithAnEmptyBody_FailsSoTheDeliveryCanBeRetried()
    {
        var sender = new InAppChannelSender(_inbox.Object);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync(MessageFor(RecipientId.New(), body: " "), TestContext.Current.CancellationToken));

        Assert.NotEmpty(failure.Message);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task Push_WithoutAProvider_FallsBackToTheInbox()
    {
        _provider.SetupGet(p => p.IsConfigured).Returns(false);

        var result = await new PushChannelSender(_provider.Object, _inbox.Object)
            .SendAsync(MessageFor(RecipientId.New()), TestContext.Current.CancellationToken);

        Assert.Equal(ChannelSendOutcome.Sent, result.Outcome);
        Assert.Single(_saved);
        _provider.Verify(p => p.SendAsync(It.IsAny<RecipientId>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Push_WithAProvider_SendsThroughItAndLeavesTheInboxAlone()
    {
        var recipient = RecipientId.New();
        _provider.SetupGet(p => p.IsConfigured).Returns(true);

        var result = await new PushChannelSender(_provider.Object, _inbox.Object)
            .SendAsync(MessageFor(recipient), TestContext.Current.CancellationToken);

        Assert.Equal(ChannelSendOutcome.Sent, result.Outcome);
        Assert.Empty(_saved);
        _provider.Verify(p => p.SendAsync(recipient, "Title", "Body", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Push_WithoutARegisteredRecipient_IsSkipped()
    {
        var result = await new PushChannelSender(_provider.Object, _inbox.Object)
            .SendAsync(MessageFor(null), TestContext.Current.CancellationToken);

        Assert.Equal(ChannelSendOutcome.Skipped, result.Outcome);
    }

    [Fact]
    public async Task Push_WithoutAProviderAndAnEmptyBody_Fails()
    {
        _provider.SetupGet(p => p.IsConfigured).Returns(false);
        var sender = new PushChannelSender(_provider.Object, _inbox.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync(MessageFor(RecipientId.New(), subject: ""), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheDefaultPushProvider_IsNotConfiguredAndRefusesToSend()
    {
        var provider = new NotConfiguredPushProvider();

        Assert.False(provider.IsConfigured);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.SendAsync(RecipientId.New(), "t", "b", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ChannelMessage_WithoutValues_HasNoJson()
    {
        Assert.Null(MessageFor(null).ValuesJson());
        Assert.Null(MessageFor(null, values: new Dictionary<string, string>()).ValuesJson());
    }
}
