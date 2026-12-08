using System.Net;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.Tests;

/// <summary>The interactive sign-in of the hosted service: password, forced change, TOTP challenge and enrollment.</summary>
public sealed class AccountSignInFlowTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string NewPassword = "Another-Str0ng-Pass!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Location(HttpResponseMessage response) => response.Headers.Location!.OriginalString;

    private Task<HttpResponseMessage> LoginAsync(BrowserSession browser, string userName, string password = AccountFixture.StrongPassword, string returnUrl = "/home")
        => browser.PostFormAsync(
            "/account/login", "/account/login", ("username", userName), ("password", password), ("returnUrl", returnUrl));

    private BrowserSession NewBrowser() => new(factory.CreateBrowser());

    /// <summary>Gives the account a confirmed TOTP enrollment and returns its secret.</summary>
    private Task<string> EnrollAsync(string userName)
        => factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var mfa = services.GetRequiredService<TotpMfaService>();
            var user = await db.Users.SingleAsync(item => item.UserName == userName, Ct);
            var secret = mfa.BeginEnrollment(user)!.Secret;
            mfa.CompleteEnrollment(user, TotpMfaService.ComputeCode(secret, factory.Clock.Now)).Should().NotBeNull();
            await db.SaveChangesAsync(Ct);
            return secret;
        });

    private async Task<ApplicationUser> LoadAsync(string userName) => await factory.ReloadUserAsync(userName);

    [Fact]
    public async Task A_return_url_that_is_not_local_is_rejected()
    {
        await factory.CreateUserAsync("flow-open-redirect");

        var response = await LoginAsync(NewBrowser(), "flow-open-redirect", returnUrl: "https://evil.example.test/");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_wrong_password_answers_401_and_counts_the_failure()
    {
        await factory.CreateUserAsync("flow-wrong");

        var response = await LoginAsync(NewBrowser(), "flow-wrong", "not-the-password");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoadAsync("flow-wrong")).AccessFailedCount.Should().Be(1);
    }

    [Fact]
    public async Task A_disabled_account_cannot_sign_in_with_the_right_password()
    {
        var user = await factory.CreateUserAsync("flow-disabled");
        await factory.InScopeAsync(async services => await services.GetRequiredService<AccountService>().DisableAsync(user.Id, Guid.NewGuid(), Ct));

        var response = await LoginAsync(NewBrowser(), "flow-disabled");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_locked_out_account_is_refused_even_with_the_right_password()
    {
        var user = await factory.CreateUserAsync("flow-locked");
        await factory.InScopeAsync(async services =>
        {
            var tracked = await services.GetRequiredService<AppDbContext>().Users.SingleAsync(item => item.Id == user.Id, Ct);
            tracked.LockoutEnd = factory.Clock.Now.UtcDateTime.AddMinutes(15);
            await services.GetRequiredService<AppDbContext>().SaveChangesAsync(Ct);
            return 0;
        });

        var response = await LoginAsync(NewBrowser(), "flow-locked");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_plain_account_signs_in_and_is_sent_back_to_the_return_url()
    {
        await factory.CreateUserAsync("flow-plain");
        var browser = NewBrowser();

        var response = await LoginAsync(browser, "flow-plain", returnUrl: "/home?x=1");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(response).Should().Be("/home?x=1");
        (await LoadAsync("flow-plain")).LastSignInAt.Should().Be(factory.Clock.Now.UtcDateTime);
        (await browser.GetAsync("/account/login?returnUrl=/back")).Headers.Location!.OriginalString.Should().Be("/back");
    }

    [Fact]
    public async Task A_forced_password_change_comes_before_the_session_and_is_validated()
    {
        await factory.CreateUserAsync("flow-forced", mustChangePassword: true);
        var browser = NewBrowser();

        var login = await LoginAsync(browser, "flow-forced");
        login.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(login).Should().Be("/account/change-password");
        (await browser.GetAsync("/account/change-password")).StatusCode.Should().Be(HttpStatusCode.OK);

        var mismatch = await browser.PostFormAsync(
            "/account/change-password", "/account/change-password",
            ("newPassword", NewPassword), ("confirmPassword", "something-else"));
        mismatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var weak = await browser.PostFormAsync(
            "/account/change-password", "/account/change-password", ("newPassword", "short"), ("confirmPassword", "short"));
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoadAsync("flow-forced")).MustChangePassword.Should().BeTrue();

        var changed = await browser.PostFormAsync(
            "/account/change-password", "/account/change-password", ("newPassword", NewPassword), ("confirmPassword", NewPassword));
        changed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(changed).Should().Be("/home");
        (await LoadAsync("flow-forced")).MustChangePassword.Should().BeFalse();
        (await LoginAsync(NewBrowser(), "flow-forced", NewPassword)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await LoginAsync(NewBrowser(), "flow-forced")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_new_password_equal_to_the_current_one_is_refused_as_reused()
    {
        await factory.CreateUserAsync("flow-reuse", mustChangePassword: true);
        var browser = NewBrowser();
        await LoginAsync(browser, "flow-reuse");

        var response = await browser.PostFormAsync(
            "/account/change-password", "/account/change-password",
            ("newPassword", AccountFixture.StrongPassword), ("confirmPassword", AccountFixture.StrongPassword));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoadAsync("flow-reuse")).MustChangePassword.Should().BeTrue();
    }

    [Fact]
    public async Task An_administrator_must_enroll_a_TOTP_device_before_getting_a_session()
    {
        await factory.CreateUserAsync("flow-admin-enroll", IdentityGroups.Admin);
        var browser = NewBrowser();

        var login = await LoginAsync(browser, "flow-admin-enroll");
        Location(login).Should().Be("/account/mfa/enroll");
        (await browser.GetAsync("/account/mfa")).Headers.Location!.OriginalString.Should().Be("/account/mfa/enroll");
        var page = await browser.GetAsync("/account/mfa/enroll");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        page.Headers.CacheControl!.NoStore.Should().BeTrue();

        var secret = await factory.InScopeAsync(async services => services.GetRequiredService<TotpMfaService>()
            .GetPendingEnrollment(await services.GetRequiredService<AppDbContext>().Users.SingleAsync(item => item.UserName == "flow-admin-enroll", Ct))!.Secret);
        var wrong = await browser.PostFormAsync("/account/mfa/enroll", "/account/mfa/enroll", ("code", "000000"));
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoadAsync("flow-admin-enroll")).MfaEnabled.Should().BeFalse();

        var done = await browser.PostFormAsync(
            "/account/mfa/enroll", "/account/mfa/enroll", ("code", TotpMfaService.ComputeCode(secret, factory.Clock.Now)));
        done.StatusCode.Should().Be(HttpStatusCode.OK);
        done.Headers.CacheControl!.NoStore.Should().BeTrue();
        var user = await LoadAsync("flow-admin-enroll");
        user.MfaEnabled.Should().BeTrue();
        user.MfaRecoveryCodesJson.Should().NotBeNullOrEmpty();
        (await browser.GetAsync("/account/login?returnUrl=/back")).Headers.Location!.OriginalString.Should().Be("/back");
        (await browser.GetAsync("/account/mfa/enroll")).Headers.Location!.OriginalString.Should().Be("/account/login");
    }

    [Fact]
    public async Task Anyone_can_turn_two_step_verification_on_and_off_from_their_session()
    {
        await factory.CreateUserAsync("flow-two-step");
        var browser = NewBrowser();
        (await browser.GetAsync("/account/two-step")).Headers.Location!.OriginalString
            .Should().Be("/account/login?returnUrl=%2Faccount%2Ftwo-step");
        await LoginAsync(browser, "flow-two-step");

        (await browser.GetAsync("/account/two-step")).StatusCode.Should().Be(HttpStatusCode.OK);
        var secret = await factory.InScopeAsync(async services => services.GetRequiredService<TotpMfaService>()
            .GetPendingEnrollment(await services.GetRequiredService<AppDbContext>().Users.SingleAsync(item => item.UserName == "flow-two-step", Ct))!.Secret);
        var wrong = await browser.PostFormAsync("/account/two-step", "/account/two-step", ("code", "000000"));
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var done = await browser.PostFormAsync(
            "/account/two-step", "/account/two-step", ("code", TotpMfaService.ComputeCode(secret, factory.Clock.Now)));
        done.StatusCode.Should().Be(HttpStatusCode.OK);
        done.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await LoadAsync("flow-two-step")).MfaEnabled.Should().BeTrue();

        var refused = await browser.PostFormAsync("/account/two-step", "/account/two-step/disable", ("code", "000000"));
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoadAsync("flow-two-step")).MfaEnabled.Should().BeTrue();

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var off = await browser.PostFormAsync(
            "/account/two-step", "/account/two-step/disable", ("code", TotpMfaService.ComputeCode(secret, factory.Clock.Now)));
        off.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await LoadAsync("flow-two-step")).MfaEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task A_user_with_TOTP_must_present_a_valid_code()
    {
        await factory.CreateUserAsync("flow-totp");
        var secret = await EnrollAsync("flow-totp");
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var browser = NewBrowser();

        var login = await LoginAsync(browser, "flow-totp");
        Location(login).Should().Be("/account/mfa");
        (await browser.GetAsync("/account/mfa")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await browser.GetAsync("/account/mfa/enroll")).Headers.Location!.OriginalString.Should().Be("/account/mfa");

        var wrong = await browser.PostFormAsync("/account/mfa", "/account/mfa", ("code", "123456"));
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoadAsync("flow-totp")).AccessFailedCount.Should().Be(1);

        var right = await browser.PostFormAsync("/account/mfa", "/account/mfa", ("code", TotpMfaService.ComputeCode(secret, factory.Clock.Now)));
        right.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(right).Should().Be("/home");
        (await LoadAsync("flow-totp")).AccessFailedCount.Should().Be(0);
        (await browser.GetAsync("/account/mfa")).Headers.Location!.OriginalString.Should().Be("/account/login");
    }

    [Fact]
    public async Task A_TOTP_code_cannot_be_used_twice()
    {
        await factory.CreateUserAsync("flow-replay");
        var secret = await EnrollAsync("flow-replay");
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var code = TotpMfaService.ComputeCode(secret, factory.Clock.Now);
        var first = NewBrowser();
        await LoginAsync(first, "flow-replay");
        (await first.PostFormAsync("/account/mfa", "/account/mfa", ("code", code))).StatusCode.Should().Be(HttpStatusCode.Redirect);
        var second = NewBrowser();
        await LoginAsync(second, "flow-replay");

        var replay = await second.PostFormAsync("/account/mfa", "/account/mfa", ("code", code));

        replay.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Repeated_wrong_codes_lock_the_account_and_end_the_pending_step()
    {
        var user = await factory.CreateUserAsync("flow-mfa-lock");
        await EnrollAsync("flow-mfa-lock");
        var browser = NewBrowser();
        await LoginAsync(browser, "flow-mfa-lock");
        await factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            (await db.Users.SingleAsync(item => item.Id == user.Id, Ct)).AccessFailedCount = factory.Services
                .GetRequiredService<Microsoft.Extensions.Options.IOptions<AccountOptions>>().Value.Lockout.MaxFailedAttempts - 1;
            await db.SaveChangesAsync(Ct);
            return 0;
        });

        var response = await browser.PostFormAsync("/account/mfa", "/account/mfa", ("code", "000000"));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(response).Should().Be("/account/login");
        (await LoadAsync("flow-mfa-lock")).LockoutEnd.Should().NotBeNull();
        (await browser.GetAsync("/account/mfa")).Headers.Location!.OriginalString.Should().Be("/account/login");
    }

    [Fact]
    public async Task A_recovery_code_replaces_the_TOTP_code_once()
    {
        await factory.CreateUserAsync("flow-recovery");
        var recoveryCodes = await factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var mfa = services.GetRequiredService<TotpMfaService>();
            var user = await db.Users.SingleAsync(item => item.UserName == "flow-recovery", Ct);
            var secret = mfa.BeginEnrollment(user)!.Secret;
            var codes = mfa.CompleteEnrollment(user, TotpMfaService.ComputeCode(secret, factory.Clock.Now))!;
            await db.SaveChangesAsync(Ct);
            return codes;
        });
        var browser = NewBrowser();
        await LoginAsync(browser, "flow-recovery");

        var used = await browser.PostFormAsync("/account/mfa", "/account/mfa", ("code", recoveryCodes[0]));
        used.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var again = NewBrowser();
        await LoginAsync(again, "flow-recovery");
        (await again.PostFormAsync("/account/mfa", "/account/mfa", ("code", recoveryCodes[0]))).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_mfa_and_enrollment_pages_need_a_pending_sign_in()
    {
        var browser = NewBrowser();

        (await browser.GetAsync("/account/mfa")).Headers.Location!.OriginalString.Should().Be("/account/login");
        (await browser.GetAsync("/account/mfa/enroll")).Headers.Location!.OriginalString.Should().Be("/account/login");
        (await browser.PostFormAsync("/account/login", "/account/mfa", ("code", "123456"))).Headers.Location!.OriginalString
            .Should().Be("/account/login");
        (await browser.PostFormAsync("/account/login", "/account/mfa/enroll", ("code", "123456"))).Headers.Location!.OriginalString
            .Should().Be("/account/login");
    }

    [Fact]
    public async Task A_pending_step_ends_when_the_account_is_disabled_meanwhile()
    {
        var user = await factory.CreateUserAsync("flow-pending-stale");
        await EnrollAsync("flow-pending-stale");
        var browser = NewBrowser();
        await LoginAsync(browser, "flow-pending-stale");
        await factory.InScopeAsync(async services =>
            await services.GetRequiredService<AccountService>().DisableAsync(user.Id, Guid.NewGuid(), Ct));

        var response = await browser.GetAsync("/account/mfa");

        response.Headers.Location!.OriginalString.Should().Be("/account/login");
    }

    [Fact]
    public async Task Changing_the_password_while_signed_in_keeps_this_browser_and_ends_the_others()
    {
        await factory.CreateUserAsync("flow-voluntary");
        var browser = NewBrowser();
        await LoginAsync(browser, "flow-voluntary");
        var other = NewBrowser();
        await LoginAsync(other, "flow-voluntary");
        (await browser.GetAsync("/account/change-password?returnUrl=/back")).StatusCode.Should().Be(HttpStatusCode.OK);

        var wrongCurrent = await browser.PostFormAsync(
            "/account/change-password", "/account/change-password",
            ("currentPassword", "wrong-current"), ("newPassword", NewPassword), ("confirmPassword", NewPassword));
        wrongCurrent.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var changed = await browser.PostFormAsync(
            "/account/change-password", "/account/change-password",
            ("currentPassword", AccountFixture.StrongPassword), ("newPassword", NewPassword), ("confirmPassword", NewPassword));

        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await LoginAsync(NewBrowser(), "flow-voluntary", NewPassword)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await browser.GetAsync("/account/change-password")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync("/account/change-password")).Headers.Location!.OriginalString.Should().StartWith("/account/login");
    }

    [Fact]
    public async Task Changing_the_password_needs_a_session()
    {
        var browser = NewBrowser();

        (await browser.GetAsync("/account/change-password")).Headers.Location!.OriginalString.Should().Be("/account/login?returnUrl=%2Faccount%2Fchange-password");
        (await browser.PostFormAsync("/account/login", "/account/change-password", ("newPassword", NewPassword), ("confirmPassword", NewPassword)))
            .Headers.Location!.OriginalString.Should().Be("/account/login");
    }

    [Fact]
    public async Task The_voluntary_change_only_continues_to_registered_portal_addresses()
    {
        await factory.CreateUserAsync("flow-portal");
        var browser = NewBrowser();
        await LoginAsync(browser, "flow-portal");

        var registered = await browser.GetAsync("/account/change-password?returnUrl=" + IdentityApiFactory.AdminRedirectUri);
        var foreign = await browser.GetAsync("/account/change-password?returnUrl=https://evil.example.test/x");
        var insecure = await browser.GetAsync("/account/change-password?returnUrl=http://admin.example.test/signin-oidc");

        (await BrowserSession.BodyAsync(registered)).Should().Contain(IdentityApiFactory.AdminRedirectUri);
        (await BrowserSession.BodyAsync(foreign)).Should().NotContain("evil.example.test");
        (await BrowserSession.BodyAsync(insecure)).Should().NotContain("http://admin.example.test");
    }
}
