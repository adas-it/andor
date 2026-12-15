using Andor.Foundation.Application;
using Andor.Onboarding.Service.Consumers;
using Andor.Onboarding.Service.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Onboarding.ComponentTests.Consumers;

/// <summary>
/// The consumer that forwards a verified sign-up to Users as a provisioning request, plus the lifecycle and
/// error behavior the three Onboarding consumers share.
/// </summary>
public sealed class UserProvisioningRequestConsumerTests
{
    private readonly ServiceBusHarness _bus = new();
    private readonly Mock<IMessageSenderInterface> _sender = new();
    private readonly IServiceScopeFactory _scopeFactory;

    public UserProvisioningRequestConsumerTests()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _sender.Object);
        _scopeFactory = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private UserProvisioningRequestConsumer NewConsumer() => new(
        _bus.Client,
        Options.Create(new UserProvisioningRequestSubscriptionOptions { TopicName = "user-verified", SubscriptionName = "provisioning" }),
        _scopeFactory,
        NullLogger<UserProvisioningRequestConsumer>.Instance);

    [Fact]
    public async Task SignupVerified_QueuesTheProvisioningRequestAndCompletes()
    {
        var userId = Guid.NewGuid();
        var languageId = Guid.NewGuid();
        var expiresAt = new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        object? sent = null;
        string? messageId = null;
        string? queueKey = null;
        _sender.Setup(s => s.QueueSendAsync(It.IsAny<string>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, object, string, CancellationToken>((k, d, m, _) => { queueKey = k; sent = d; messageId = m; })
            .Returns(Task.CompletedTask);

        var message = await _bus.DeliverAsync(NewConsumer(), null, ServiceBusHarness.Json(new
        {
            EventName = "SignupVerifiedDomainEvent",
            UserId = userId,
            Name = "Ana",
            Email = "ana@familybudget.test",
            PasswordSetupTicketHash = "hash",
            PasswordSetupTicketExpiresAt = expiresAt,
            PreferredLanguageId = languageId,
            MarketingOptIn = true,
            TermsAndConditionsAccepted = true,
            PrivacyPolicyAccepted = false,
        }), TestContext.Current.CancellationToken);

        queueKey.Should().Be("UserProvisioning");
        messageId.Should().Be($"user-provisioning-{userId:N}");
        sent.Should().BeEquivalentTo(new UserProvisioningRequestMessage(userId, "Ana", "ana@familybudget.test", "hash",
            expiresAt, languageId, true, true, false));
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task SignupFromInvite_PassesTheInviteAndTheSkip()
    {
        var userId = Guid.NewGuid();
        var inviteId = Guid.NewGuid();
        object? sent = null;
        _sender.Setup(s => s.QueueSendAsync(It.IsAny<string>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, object, string, CancellationToken>((_, d, _, _) => sent = d)
            .Returns(Task.CompletedTask);

        _ = await _bus.DeliverAsync(NewConsumer(), null, ServiceBusHarness.Json(new
        {
            EventName = "SignupVerifiedDomainEvent",
            UserId = userId,
            Name = "Bia",
            Email = "bia@familybudget.test",
            PasswordSetupTicketHash = "hash",
            PasswordSetupTicketExpiresAt = DateTime.UtcNow,
            PreferredLanguageId = Guid.NewGuid(),
            MarketingOptIn = false,
            TermsAndConditionsAccepted = true,
            PrivacyPolicyAccepted = true,
            InviteId = inviteId,
            SkipPersonalAccount = true,
        }), TestContext.Current.CancellationToken);

        var request = sent.Should().BeOfType<UserProvisioningRequestMessage>().Subject;
        request.InviteId.Should().Be(inviteId);
        request.SkipPersonalAccount.Should().BeTrue();
    }

    [Fact]
    public async Task OtherEvents_AreCompletedWithoutQueueingAnything()
    {
        var message = await _bus.DeliverAsync(NewConsumer(), null,
            ServiceBusHarness.Json(new { EventName = "SignupCodeGenerated" }), TestContext.Current.CancellationToken);

        _sender.VerifyNoOtherCalls();
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public void SubscriptionOptions_DefaultToEmptyNames()
    {
        var options = new UserProvisioningRequestSubscriptionOptions();

        options.TopicName.Should().BeEmpty();
        options.SubscriptionName.Should().BeEmpty();
    }
}
