using Andor.Application.Communications.Interfaces;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Moq;

namespace Andor.Communications.ComponentTests;

/// <summary>E-mail channel: what reaches the SMTP gateway and what is skipped (e2e test users, work item #105).</summary>
public class EmailChannelSenderTests
{
    private readonly Mock<ISMTP> _smtp = new();

    private Task<ChannelSendResult> SendTo(string? email) =>
        new EmailChannelSender(_smtp.Object).SendAsync(
            new ChannelMessage(Guid.NewGuid(), "signup-code", null, email, "Subject", "Body"), CancellationToken.None);

    [Fact]
    public async Task Sends_to_a_real_address()
    {
        var result = await SendTo("maria@example.com");

        result.Outcome.Should().Be(ChannelSendOutcome.Sent);
        _smtp.Verify(s => s.Handler("maria@example.com", "Body", "Subject", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("e2e+run1-1@familybudget.test")]
    [InlineData(" E2E+Run1-2@FamilyBudget.TEST ")]
    public async Task Never_sends_to_test_addresses(string email)
    {
        var result = await SendTo(email);

        result.Outcome.Should().Be(ChannelSendOutcome.Skipped);
        result.Reason.Should().Contain(EmailChannelSender.TestEmailDomain);
        _smtp.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task Skips_a_recipient_without_address(string? email)
    {
        var result = await SendTo(email);

        result.Outcome.Should().Be(ChannelSendOutcome.Skipped);
        _smtp.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Sends_to_a_lookalike_domain()
    {
        var result = await SendTo("ana@familybudget.test.example.com");

        result.Outcome.Should().Be(ChannelSendOutcome.Sent);
    }
}
