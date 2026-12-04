using Andor.Communications.Contracts.Requests;
using Andor.Foundation.Application;
using Andor.Onboarding.Domain.Errors;
using Moq;

namespace Andor.Onboarding.Infrastructure.Tests;

public class CommunicationRequestClientTests
{
    private readonly Mock<IMessageSenderInterface> _sender = new();

    [Fact]
    public async Task RequestAsync_PublishesTheNotificationTypeOntoRequestNotification()
    {
        object? published = null;
        _sender.Setup(s => s.QueueSendAsync("RequestNotification", It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, object, string, CancellationToken>((_, data, _, _) => published = data)
            .Returns(Task.CompletedTask);
        var userId = Guid.NewGuid();

        var result = await new CommunicationRequestClient(_sender.Object)
            .RequestAsync("welcome", userId, null, null, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        published.Should().BeEquivalentTo(new RequestNotificationInput(Type: "welcome", UserId: userId, Trigger: "onboarding"));
    }

    [Fact]
    public async Task RequestAsync_WhenPublishingFails_ReturnsADomainFailure()
    {
        _sender.Setup(s => s.QueueSendAsync(It.IsAny<string>(), It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("no queue"));

        var result = await new CommunicationRequestClient(_sender.Object)
            .RequestAsync("welcome", Guid.NewGuid(), null, null, null, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().ContainSingle(e => e.Error == SignupErrorCodes.CommunicationRequestFailed);
    }
}
