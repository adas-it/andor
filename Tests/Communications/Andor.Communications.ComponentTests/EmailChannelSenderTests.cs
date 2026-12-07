using Andor.Application.Common;
using Andor.Application.Communications.Interfaces;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Communications.ComponentTests;

/// <summary>E-mail channel: what reaches the SMTP gateway and what is skipped (e2e test users, work item #105).</summary>
public class EmailChannelSenderTests
{
    private readonly Mock<ISMTP> _smtp = new();
    private readonly ApplicationSettings _settings = new() { SmtpConfig = new SmtpConfig { Username = "sender@example.com" } };

    private Task<ChannelSendResult> SendTo(string? email) =>
        new EmailChannelSender(_smtp.Object, Options.Create(_settings)).SendAsync(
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

    [Theory]
    [InlineData("inbox@example.com", "inbox@example.com")]
    [InlineData(null, "sender@example.com")]
    public async Task The_team_address_goes_to_the_contact_inbox_or_the_smtp_account(string? configured, string expected)
    {
        _settings.ContactEmail = configured;

        var result = await SendTo(EmailChannelSender.TeamAddress);

        result.Outcome.Should().Be(ChannelSendOutcome.Sent);
        _smtp.Verify(s => s.Handler(expected, "Body", "Subject", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task The_team_address_without_any_inbox_is_skipped()
    {
        _settings.SmtpConfig = null;

        var result = await SendTo(EmailChannelSender.TeamAddress);

        result.Outcome.Should().Be(ChannelSendOutcome.Skipped);
        _smtp.VerifyNoOtherCalls();
    }
}
