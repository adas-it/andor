using Andor.Application.Common;
using Andor.Infrastructure.Communication.Gateway;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Infrastructure.Tests;

/// <summary>
/// What the SMTP gateway checks before it opens a connection. A real SmtpClient is never connected: every case ends
/// before the send, so no mail server or network is involved.
/// </summary>
public class SmtpConfigurationTests
{
    private static SmtpConfig Complete() => new()
    {
        Smtp = "smtp.invalid",
        Port = 587,
        Username = "sender@example.com",
        Password = "not-a-real-password",
        DisplayName = "Family Budget",
    };

    private static Smtp Gateway(ApplicationSettings settings) => new(Options.Create(settings));

    private static Task Send(Smtp gateway, string to = "ana@example.com")
        => gateway.Handler(to, "<p>Hello</p>", "Subject", TestContext.Current.CancellationToken);

    [Fact]
    public async Task WithoutTheSmtpSection_TheFailureNamesTheSection()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Send(Gateway(new ApplicationSettings())));

        failure.Message.Should().Contain("ApplicationSettings:SmtpConfig");
    }

    [Fact]
    public async Task WithAnIncompleteSection_TheFailureListsEveryMissingSetting()
    {
        var settings = new ApplicationSettings { SmtpConfig = new SmtpConfig { Smtp = " ", Port = null, Username = null, Password = "" } };

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Send(Gateway(settings)));

        failure.Message.Should().Contain("missing: Smtp, Port, Username, Password");
    }

    [Fact]
    public async Task WithOnlyThePasswordMissing_OnlyThePasswordIsReported()
    {
        var config = Complete();
        config.Password = null;

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Send(Gateway(new ApplicationSettings { SmtpConfig = config })));

        failure.Message.Should().EndWith("(missing: Password).");
    }

    [Fact]
    public async Task ARecipientThatIsNotAnAddress_IsRejectedBeforeAnyConnection()
    {
        await Assert.ThrowsAsync<FormatException>(() => Send(Gateway(new ApplicationSettings { SmtpConfig = Complete() }), "not an address"));
    }

    [Fact]
    public async Task ASenderThatIsNotAnAddress_IsRejectedBeforeAnyConnection()
    {
        var config = Complete();
        config.Username = "not an address";

        await Assert.ThrowsAsync<FormatException>(() => Send(Gateway(new ApplicationSettings { SmtpConfig = config })));
    }

    [Fact]
    public async Task TheTestAddress_ReplacesTheRecipient()
    {
        // The test address is parsed in place of the real recipient, so a malformed one is what fails here.
        var config = Complete();
        config.EmailTest = "not an address";

        await Assert.ThrowsAsync<FormatException>(() => Send(Gateway(new ApplicationSettings { SmtpConfig = config }), "ana@example.com"));
    }
}
