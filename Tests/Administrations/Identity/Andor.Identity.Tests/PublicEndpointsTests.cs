using System.Net;
using System.Net.Http.Json;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Andor.Identity.RestApi.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.Tests;

/// <summary>The anonymous endpoints of the service: self registration, the first-password endpoint and the e2e test support.</summary>
public sealed class PublicEndpointsTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Ticket = "dGlja2V0LXZhbHVlLWZvci1odHRwLXRlc3RzLTEyMzQ1Njc4OQ";
    private const string Route = "/api/account/initial-password";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<ApplicationUser> ProvisionAsync(string email, DateTime? expiresAt = null, string ticket = Ticket)
        => factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                PasswordSetupTicketHash = PasswordSetupTicket.Hash(ticket),
                PasswordSetupTicketExpiresAt = expiresAt ?? factory.Clock.Now.UtcDateTime.AddMinutes(30),
            };
            _ = user.AddMembership(IdentityGroups.Users, UserGroupSources.System, factory.Clock.Now.UtcDateTime);
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            return user;
        });

    private Task<HttpResponseMessage> SetPasswordAsync(Guid userId, string? ticket, string? password)
        => factory.CreateBrowser().PostAsJsonAsync(Route, new { userId, ticket, password }, Ct);

    [Fact]
    public async Task Registering_creates_an_account_in_the_default_group_and_rejects_duplicates_and_blanks()
    {
        var client = factory.CreateBrowser();

        var created = await client.PostAsJsonAsync("/api/auth/register", new { userName = "reg-new", password = AccountFixture.StrongPassword }, Ct);
        var duplicate = await client.PostAsJsonAsync("/api/auth/register", new { userName = "reg-new", password = AccountFixture.StrongPassword }, Ct);
        var blank = await client.PostAsJsonAsync("/api/auth/register", new { userName = " ", password = AccountFixture.StrongPassword }, Ct);
        var noPassword = await client.PostAsJsonAsync("/api/auth/register", new { userName = "reg-nopass", password = "" }, Ct);

        created.StatusCode.Should().Be(HttpStatusCode.OK);
        var stored = await factory.ReloadUserAsync("reg-new");
        stored.IsInGroup(IdentityGroups.Users).Should().BeTrue();
        stored.PasswordHash.Should().NotBeNullOrEmpty().And.NotBe(AccountFixture.StrongPassword);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await duplicate.Content.ReadAsStringAsync(Ct)).Should().Contain("duplicate_username");
        blank.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        noPassword.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_first_password_is_set_once_with_the_ticket_and_then_signs_in()
    {
        var user = await ProvisionAsync("first-ok@example.test");

        var response = await SetPasswordAsync(user.Id, Ticket, AccountFixture.StrongPassword);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var stored = await factory.ReloadUserAsync("first-ok@example.test");
        stored.PasswordSetupTicketHash.Should().BeNull();
        var login = new BrowserSession(factory.CreateBrowser());
        (await login.PostFormAsync("/account/login", "/account/login", ("username", "first-ok@example.test"),
            ("password", AccountFixture.StrongPassword), ("returnUrl", "/"))).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await SetPasswordAsync(user.Id, Ticket, AccountFixture.StrongPassword)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_first_password_endpoint_answers_each_failure_distinctly()
    {
        var user = await ProvisionAsync("first-bad@example.test");

        var wrongTicket = await SetPasswordAsync(user.Id, "another-ticket", AccountFixture.StrongPassword);
        var weak = await SetPasswordAsync(user.Id, Ticket, "short");
        var notProvisioned = await SetPasswordAsync(Guid.NewGuid(), Ticket, AccountFixture.StrongPassword);
        var emptyId = await SetPasswordAsync(Guid.Empty, Ticket, AccountFixture.StrongPassword);

        wrongTicket.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await wrongTicket.Content.ReadAsStringAsync(Ct)).Should().Contain(InitialPasswordError.InvalidTicket);
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await weak.Content.ReadAsStringAsync(Ct)).Should().Contain(InitialPasswordError.WeakPassword);
        notProvisioned.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await notProvisioned.Content.ReadAsStringAsync(Ct)).Should().Contain(InitialPasswordError.ProvisioningPending);
        emptyId.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.ReloadUserAsync("first-bad@example.test")).PasswordHash.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task An_expired_ticket_is_refused()
    {
        var user = await ProvisionAsync("first-expired@example.test", factory.Clock.Now.UtcDateTime.AddMinutes(-1));

        var response = await SetPasswordAsync(user.Id, Ticket, AccountFixture.StrongPassword);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.ReloadUserAsync("first-expired@example.test")).PasswordHash.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task Guessing_tickets_for_one_account_is_limited_per_user()
    {
        var user = await ProvisionAsync("first-limited@example.test");
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < InitialPasswordRateLimits.PermitLimit + 1; attempt++)
            statuses.Add((await SetPasswordAsync(user.Id, $"guess-{attempt}", AccountFixture.StrongPassword)).StatusCode);

        statuses.Take(InitialPasswordRateLimits.PermitLimit).Should().OnlyContain(status => status == HttpStatusCode.BadRequest);
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests);
        (await SetPasswordAsync(user.Id, Ticket, AccountFixture.StrongPassword)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Test_support_disables_only_users_of_the_reserved_domain()
    {
        await factory.CreateUserAsync("tsup-keep@example.test");
        await factory.CreateUserAsync("tsup-gone@familybudget.test");
        var client = factory.CreateBrowser();

        (await client.DeleteAsync("/v1/test-support/users?email=tsup-gone@familybudget.test", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.DeleteAsync("/v1/test-support/users?email=tsup-keep@example.test", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await factory.ReloadUserAsync("tsup-gone@familybudget.test")).Enabled.Should().BeFalse();
        (await factory.ReloadUserAsync("tsup-keep@example.test")).Enabled.Should().BeTrue();
    }
}
