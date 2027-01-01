using System.Net;
using Andor.Identity.Application;
using Andor.Identity.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.Identity.Tests;

/// <summary>"Forgot password" in the hosted service: the request, the page of the e-mail link and the new password.</summary>
public sealed class PasswordResetPagesTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string NewPassword = "Another-Str0ng-Pass!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Mailbox : IPasswordResetSender
    {
        public List<(Guid UserId, string Ticket)> Sent { get; } = [];

        public List<string?> Clients { get; } = [];

        public bool IsAvailable => true;

        public void Send(Guid userId, string email, string? name, string ticket, string? acceptLanguage, string? client = null)
        {
            Sent.Add((userId, ticket));
            Clients.Add(client);
        }
    }

    [Fact]
    public async Task The_link_sent_by_e_mail_sets_the_new_password()
    {
        await factory.CreateUserAsync("pages-reset");
        var mailbox = new Mailbox();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IPasswordResetSender>(mailbox)));
        var browser = new BrowserSession(host.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") }));

        var login = await browser.GetAsync("/account/login");
        (await login.Content.ReadAsStringAsync(Ct)).Should().Contain("/account/forgot-password");

        var asked = await browser.PostFormAsync("/account/forgot-password", "/account/forgot-password", ("username", "pages-reset"));
        asked.StatusCode.Should().Be(HttpStatusCode.OK);
        var (userId, ticket) = mailbox.Sent.Should().ContainSingle().Subject;

        var page = $"/account/reset-password?user={userId:D}&ticket={ticket}";
        var opened = await browser.GetAsync(page);
        opened.StatusCode.Should().Be(HttpStatusCode.OK);
        opened.Headers.GetValues("Referrer-Policy").Should().Contain("no-referrer");

        var mismatch = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", NewPassword), ("confirmPassword", "other"));
        mismatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var done = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", NewPassword), ("confirmPassword", NewPassword));
        done.StatusCode.Should().Be(HttpStatusCode.OK);

        var again = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", NewPassword), ("confirmPassword", NewPassword));
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_Lemven_client_keeps_the_Lemven_look_and_goes_back_to_the_landing_page()
    {
        await factory.CreateUserAsync("pages-lemven");
        var mailbox = new Mailbox();
        using var host = factory.WithWebHostBuilder(b =>
        {
            _ = b.UseSetting("Identity:Lemven:LandingUrl", "https://lemven.example.test/");
            _ = b.ConfigureTestServices(s => s.AddSingleton<IPasswordResetSender>(mailbox));
        });
        var browser = new BrowserSession(host.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") }));

        var form = await browser.GetAsync("/account/forgot-password?client=kenobi");
        var html = await form.Content.ReadAsStringAsync(Ct);
        html.Should().Contain("LEMVEN").And.Contain("name=\"client\" value=\"kenobi\"");

        var asked = await browser.PostFormAsync("/account/forgot-password?client=kenobi", "/account/forgot-password",
            ("username", "pages-lemven"), ("client", "kenobi"));
        (await asked.Content.ReadAsStringAsync(Ct)).Should().Contain("LEMVEN");
        var (userId, ticket) = mailbox.Sent.Should().ContainSingle().Subject;
        mailbox.Clients.Should().Equal("kenobi");

        var page = $"/account/reset-password?user={userId:D}&ticket={ticket}&client=kenobi";
        (await (await browser.GetAsync(page)).Content.ReadAsStringAsync(Ct)).Should().Contain("LEMVEN");
        var done = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", NewPassword), ("confirmPassword", NewPassword), ("client", "kenobi"));
        var body = await done.Content.ReadAsStringAsync(Ct);
        body.Should().Contain("LEMVEN").And.Contain("https://lemven.example.test/");
    }

    [Fact]
    public async Task The_Lemven_pages_show_the_errors_and_fall_back_to_the_address_of_Kenobi()
    {
        await factory.CreateUserAsync("pages-lemven-errors");
        var mailbox = new Mailbox();
        using var host = factory.WithWebHostBuilder(b =>
        {
            _ = b.ConfigureTestServices(s => s.AddSingleton<IPasswordResetSender>(mailbox));
        });
        var browser = new BrowserSession(host.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") }));
        await browser.PostFormAsync("/account/forgot-password?client=kenobi", "/account/forgot-password", ("username", "pages-lemven-errors"), ("client", "kenobi"));
        var (userId, ticket) = mailbox.Sent.Should().ContainSingle().Subject;
        var page = $"/account/reset-password?user={userId:D}&ticket={ticket}&client=kenobi";

        var weak = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", "weak"), ("confirmPassword", "weak"), ("client", "kenobi"));
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await weak.Content.ReadAsStringAsync(Ct)).Should().Contain("LEMVEN");

        var mismatch = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", NewPassword), ("confirmPassword", "other"), ("client", "kenobi"));
        mismatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var done = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", NewPassword), ("confirmPassword", NewPassword), ("client", "kenobi"));
        (await done.Content.ReadAsStringAsync(Ct)).Should().Contain("href=\"https://kenobi.example.test/\"");

        var again = await browser.PostFormAsync(page, "/account/reset-password",
            ("user", userId.ToString()), ("ticket", ticket), ("newPassword", NewPassword), ("confirmPassword", NewPassword), ("client", "kenobi"));
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await again.Content.ReadAsStringAsync(Ct)).Should().Contain("LEMVEN");
    }

    [Theory]
    [InlineData("en-US,en;q=0.9", "en")]
    [InlineData("es-ES", "es")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData(null, "pt-BR")]
    public void The_Lemven_texts_follow_the_browser_language_and_explain_each_error(string? header, string language)
    {
        var texts = Andor.Identity.RestApi.Controllers.LemvenPasswordTexts.For(header);

        texts.Language.Should().Be(language);
        foreach (var code in new[] { "PasswordMismatch", "PasswordReused", "InvalidLink", "AccountLocked", "PasswordRequired", "Policy", "other", null })
            texts.ErrorText(code, 10).Should().NotBeNull();
    }

    [Fact]
    public async Task An_unknown_client_keeps_the_admin_pages()
    {
        var mailbox = new Mailbox();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IPasswordResetSender>(mailbox)));
        var browser = new BrowserSession(host.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") }));

        var form = await browser.GetAsync("/account/forgot-password?client=other");

        (await form.Content.ReadAsStringAsync(Ct)).Should().NotContain("LEMVEN");
    }

    [Fact]
    public async Task Without_configuration_the_pages_send_back_to_the_login()
    {
        var browser = new BrowserSession(factory.CreateBrowser());

        var page = await browser.GetAsync("/account/forgot-password");

        page.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task A_configured_sender_is_available_and_does_not_make_the_caller_wait()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:PublicUrl"] = "https://login.example.test",
            ["ServiceBus:Queues:RequestNotification:QueueName"] = "request-notification",
            ["ServiceBus:Queues:RequestNotification:ConnectionString"] =
                "Endpoint=sb://nowhere.invalid/;SharedAccessKeyName=send;SharedAccessKey=dGVzdA==",
        }).Build();
        await using var sender = new PasswordResetSender(configuration, NullLogger<PasswordResetSender>.Instance);

        sender.IsAvailable.Should().BeTrue();
        sender.Send(Guid.NewGuid(), "ana@example.test", "Ana", "ticket", "en");
    }
}
