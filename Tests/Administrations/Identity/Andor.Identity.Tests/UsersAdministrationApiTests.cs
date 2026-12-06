using System.Net;
using System.Net.Http.Json;
using Andor.ComponentTests.Common;
using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.Tests;

/// <summary>The user administration API of the portal, over HTTP: access rules, creation, search and account state changes.</summary>
public sealed class UsersAdministrationApiTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CreateLocalUserRequest NewUser(string userName, string group = IdentityGroups.Users, string password = AccountFixture.StrongPassword)
        => new()
        {
            FullName = $"Full {userName}",
            UserName = userName,
            Email = $"{userName}@example.test",
            GroupId = group,
            Password = password,
        };

    private async Task UpdateAsync(string userName, Action<ApplicationUser> change)
        => await factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            change(await db.Users.SingleAsync(user => user.UserName == userName, Ct));
            await db.SaveChangesAsync(Ct);
            return 0;
        });

    private Task<List<AuditEntry>> AuditOfAsync(string action, string? target = null)
        => factory.InScopeAsync(async services => await services.GetRequiredService<AppDbContext>().AuditEntries.AsNoTracking()
            .Where(entry => entry.Action == action && (target == null || entry.TargetName == target)).ToListAsync(Ct));

    [Fact]
    public async Task The_administration_api_rejects_anonymous_callers_other_groups_and_tokens_without_the_scope()
    {
        var anonymous = factory.CreateAdminClient();
        anonymous.SetAnonymous();
        var plainUser = factory.CreateAdminClient(new TestUser(Guid.NewGuid(), IdentityGroups.Users));
        var noScope = factory.CreateAdminClient();
        noScope.SetTestScopes();

        (await anonymous.GetAsync("/v1/users/search", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await plainUser.GetAsync("/v1/users/search", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await noScope.GetAsync("/v1/users/search", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Creating_a_user_stores_the_account_and_audits_it()
    {
        var response = await factory.CreateAdminClient().PostJsonAsync("/v1/users", NewUser("adm-create"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = (await response.ReadEnvelopeAsync<CreateLocalUserResponse>()).Data!;
        body.UserName.Should().Be("adm-create");
        body.GroupId.Should().Be(IdentityGroups.Users);
        body.MustChangePassword.Should().BeTrue();
        var stored = await factory.ReloadUserAsync("adm-create");
        stored.Id.Should().Be(body.Id);
        stored.PasswordHash.Should().NotBeNullOrEmpty().And.NotContain(AccountFixture.StrongPassword);
        (await AuditOfAsync(AuditActions.UserCreated, "adm-create")).Should().ContainSingle()
            .Which.Outcome.Should().Be(AuditOutcomes.Success);
    }

    [Fact]
    public async Task Creating_a_user_reports_bad_input_with_a_specific_status()
    {
        var client = factory.CreateAdminClient();
        await client.PostJsonAsync("/v1/users", NewUser("adm-dup"));

        var duplicate = await client.PostJsonAsync("/v1/users", NewUser("adm-dup"));
        var weak = await client.PostJsonAsync("/v1/users", NewUser("adm-weak", password: "short"));
        var unknownGroup = await client.PostJsonAsync("/v1/users", NewUser("adm-nogroup", group: "Nobody"));
        var invalid = await client.PostJsonAsync("/v1/users", new { userName = "adm-invalid" });

        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await duplicate.ErrorCodesAsync()).Should().Contain(AccountErrors.UserNameTaken);
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        unknownGroup.StatusCode.Should().Be(HttpStatusCode.NotFound);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Only_a_verified_administrator_can_create_an_account_in_an_administrator_group()
    {
        var tokenOnly = await factory.CreateAdminClient().PostJsonAsync("/v1/users", NewUser("adm-elevate", IdentityGroups.Admin));
        var admin = await factory.CreateUserAsync("adm-root", IdentityGroups.Admin);

        var verified = await factory.AdminAs(admin).PostJsonAsync("/v1/users", NewUser("adm-elevate-ok", IdentityGroups.Admin));

        tokenOnly.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await tokenOnly.ErrorCodesAsync()).Should().Contain(AccountErrors.GroupManagementForbidden);
        (await AuditOfAsync(AuditActions.UserCreated, "adm-elevate")).Should().ContainSingle()
            .Which.Outcome.Should().Be(AuditOutcomes.Denied);
        verified.StatusCode.Should().Be(HttpStatusCode.Created);
        (await factory.ReloadUserAsync("adm-elevate-ok")).Group.Should().Be(IdentityGroups.Admin);
    }

    [Fact]
    public async Task Search_filters_counts_and_pages_the_accounts()
    {
        await factory.CreateUserAsync("lst-alice");
        await factory.CreateUserAsync("lst-bob", mustChangePassword: true);
        await factory.CreateUserAsync("lst-carol");
        await factory.CreateUserAsync("lst-dave");
        await factory.CreateUserAsync("lst-erin", IdentityGroups.Admin);
        await UpdateAsync("lst-carol", user => user.Enabled = false);
        await UpdateAsync("lst-dave", user => user.LockoutEnd = factory.Clock.Now.UtcDateTime.AddHours(1));
        await UpdateAsync("lst-alice", user => user.LastSignInAt = new DateTime(2098, 5, 1, 8, 0, 0, DateTimeKind.Unspecified));
        var client = factory.CreateAdminClient();

        var all = (await (await client.GetAsync("/v1/users/search?search=lst-&sortBy=username", Ct)).ReadEnvelopeAsync<UsersListResponse>()).Data!;
        all.TotalCount.Should().Be(5);
        all.Items.Select(item => item.UserName).Should().Equal("lst-alice", "lst-bob", "lst-carol", "lst-dave", "lst-erin");
        all.Items.Select(item => item.Status).Should().Equal("active", "mustChangePassword", "disabled", "locked", "active");
        all.Items[0].LastSignIn.Should().Be(new DateTime(2098, 5, 1, 8, 0, 0, DateTimeKind.Utc));
        all.Items.Should().OnlyContain(item => item.Source == "local");
        all.Summary.Should().Be(new UsersListSummaryResponse(5, 2, 1, 2));
        all.Groups.Select(group => group.Name).Should().Contain([IdentityGroups.Admin, IdentityGroups.Users]);
        all.PasswordPolicy.Should().Be(new UsersListPasswordPolicyResponse(10, true));

        var locked = (await (await client.GetAsync("/v1/users/search?search=lst-&status=locked", Ct)).ReadEnvelopeAsync<UsersListResponse>()).Data!;
        locked.Items.Should().ContainSingle().Which.UserName.Should().Be("lst-dave");

        var admins = (await (await client.GetAsync("/v1/users/search?search=lst-&groupId=Admin", Ct)).ReadEnvelopeAsync<UsersListResponse>()).Data!;
        admins.Items.Should().ContainSingle().Which.UserName.Should().Be("lst-erin");

        var external = (await (await client.GetAsync("/v1/users/search?search=lst-&source=identityProvider", Ct)).ReadEnvelopeAsync<UsersListResponse>()).Data!;
        external.TotalCount.Should().Be(0);

        var secondPage = (await (await client.GetAsync("/v1/users/search?search=lst-&sortBy=username&descending=true&pageSize=2&page=2", Ct)).ReadEnvelopeAsync<UsersListResponse>()).Data!;
        secondPage.Page.Should().Be(2);
        secondPage.Items.Select(item => item.UserName).Should().Equal("lst-carol", "lst-bob");

        var beyond = (await (await client.GetAsync("/v1/users/search?search=lst-&pageSize=2&page=99", Ct)).ReadEnvelopeAsync<UsersListResponse>()).Data!;
        beyond.Page.Should().Be(3);
        beyond.Items.Should().ContainSingle();
    }

    [Theory]
    [InlineData("name", false, "srch-sort-a,srch-sort-b,srch-sort-c")]
    [InlineData("name", true, "srch-sort-c,srch-sort-b,srch-sort-a")]
    [InlineData("username", true, "srch-sort-c,srch-sort-b,srch-sort-a")]
    [InlineData("email", false, "srch-sort-a,srch-sort-b,srch-sort-c")]
    [InlineData("email", true, "srch-sort-c,srch-sort-b,srch-sort-a")]
    [InlineData("status", false, "srch-sort-a,srch-sort-c,srch-sort-b")]
    [InlineData("status", true, "srch-sort-b,srch-sort-c,srch-sort-a")]
    [InlineData("lastSignIn", false, "srch-sort-a,srch-sort-b,srch-sort-c")]
    [InlineData("lastSignIn", true, "srch-sort-c,srch-sort-b,srch-sort-a")]
    [InlineData("source", false, "srch-sort-a,srch-sort-b,srch-sort-c")]
    [InlineData("source", true, "srch-sort-c,srch-sort-b,srch-sort-a")]
    public async Task Search_sorts_by_each_column(string sortBy, bool descending, string expectedOrder)
    {
        await EnsureSortUsersAsync();

        var response = await factory.CreateAdminClient().GetAsync(
            $"/v1/users/search?search=srch-sort-&sortBy={sortBy}&descending={descending.ToString().ToLowerInvariant()}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var users = (await response.ReadEnvelopeAsync<UsersListResponse>()).Data!;
        users.Items.Select(item => item.UserName).Should().Equal(expectedOrder.Split(','));
    }

    [Theory]
    [InlineData(false, "srch-sort-b")]
    [InlineData(true, "srch-sort-b")]
    public async Task Search_sorts_by_group(bool descending, string administrator)
    {
        await EnsureSortUsersAsync();

        var response = await factory.CreateAdminClient().GetAsync(
            $"/v1/users/search?search=srch-sort-&sortBy=group&descending={descending.ToString().ToLowerInvariant()}", Ct);

        var names = (await response.ReadEnvelopeAsync<UsersListResponse>()).Data!.Items.Select(item => item.UserName).ToArray();
        (descending ? names[^1] : names[0]).Should().Be(administrator);
        names.Should().BeEquivalentTo("srch-sort-a", "srch-sort-b", "srch-sort-c");
    }

    // a: Users, active, signed in earliest. b: Admin, mustChangePassword. c: Users, disabled, signed in latest.
    private async Task EnsureSortUsersAsync()
    {
        await factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            if (await db.Users.AnyAsync(user => user.UserName == "srch-sort-a", Ct))
                return 0;

            var accounts = services.GetRequiredService<AccountService>();
            foreach (var (name, group, change) in new (string, string, bool)[]
                     {
                         ("srch-sort-a", IdentityGroups.Users, false), ("srch-sort-b", IdentityGroups.Admin, true), ("srch-sort-c", IdentityGroups.Users, false),
                     })
                (await accounts.CreateUserAsync(name, name, $"{name}@example.test", null, group, AccountFixture.StrongPassword, true, change, Ct))
                    .Result.Succeeded.Should().BeTrue();

            return 0;
        });
        await UpdateAsync("srch-sort-c", user => user.Enabled = false);
        await UpdateAsync("srch-sort-a", user => user.LastSignInAt = new DateTime(2098, 1, 1));
        await UpdateAsync("srch-sort-b", user => user.LastSignInAt = new DateTime(2098, 2, 1));
        await UpdateAsync("srch-sort-c", user => user.LastSignInAt = new DateTime(2098, 3, 1));
    }

    [Fact]
    public async Task Search_rejects_unsupported_filters()
    {
        var client = factory.CreateAdminClient();

        (await client.GetAsync("/v1/users/search?status=bogus", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/v1/users/search?source=bogus", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/v1/users/search?sortBy=password", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Search_treats_wildcard_characters_in_the_text_literally()
    {
        await factory.CreateUserAsync("wild_card%user");
        await factory.CreateUserAsync("wildXcardXuser");
        var client = factory.CreateAdminClient();

        var users = (await (await client.GetAsync("/v1/users/search?search=wild_card%25", Ct)).ReadEnvelopeAsync<UsersListResponse>()).Data!;

        users.Items.Should().ContainSingle().Which.UserName.Should().Be("wild_card%user");
    }

    [Fact]
    public async Task An_administrator_resets_a_password_and_the_account_must_change_it()
    {
        var user = await factory.CreateUserAsync("adm-reset");
        var client = factory.CreateAdminClient();

        var reset = await client.PatchAsync($"/v1/users/{user.Id}/password", JsonContent.Create(new { password = "Reset-Passw0rd!x", mustChangePassword = true }), Ct);
        var weak = await client.PatchAsync($"/v1/users/{user.Id}/password", JsonContent.Create(new { password = "short" }), Ct);
        var missing = await client.PatchAsync($"/v1/users/{Guid.NewGuid()}/password", JsonContent.Create(new { password = "Reset-Passw0rd!x" }), Ct);

        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var stored = await factory.ReloadUserAsync("adm-reset");
        stored.MustChangePassword.Should().BeTrue();
        stored.SecurityStamp.Should().NotBe(user.SecurityStamp);
        (await AuditOfAsync(AuditActions.UserPasswordReset)).Should().Contain(entry => entry.TargetId == user.Id.ToString("D"));
    }

    [Fact]
    public async Task Disable_enable_and_unlock_change_the_account_state_and_are_audited()
    {
        var user = await factory.CreateUserAsync("adm-state");
        await UpdateAsync("adm-state", account =>
        {
            account.LockoutEnd = factory.Clock.Now.UtcDateTime.AddHours(1);
            account.AccessFailedCount = 3;
        });
        var client = factory.CreateAdminClient();

        (await client.PatchAsync($"/v1/users/{user.Id}/unlock", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var unlocked = await factory.ReloadUserAsync("adm-state");
        unlocked.LockoutEnd.Should().BeNull();
        unlocked.AccessFailedCount.Should().Be(0);

        (await client.PatchAsync($"/v1/users/{user.Id}/disable", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await factory.ReloadUserAsync("adm-state")).Enabled.Should().BeFalse();

        (await client.PatchAsync($"/v1/users/{user.Id}/enable", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await factory.ReloadUserAsync("adm-state")).Enabled.Should().BeTrue();

        (await client.PatchAsync($"/v1/users/{Guid.NewGuid()}/disable", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuditOfAsync(AuditActions.UserDisabled)).Should().Contain(entry => entry.TargetId == user.Id.ToString("D"));
        (await AuditOfAsync(AuditActions.UserEnabled)).Should().Contain(entry => entry.TargetId == user.Id.ToString("D"));
        (await AuditOfAsync(AuditActions.UserUnlocked)).Should().Contain(entry => entry.TargetId == user.Id.ToString("D"));
    }

    [Fact]
    public async Task An_administrator_cannot_disable_themselves()
    {
        var admin = await factory.CreateUserAsync("adm-self", IdentityGroups.Admin);

        var response = await factory.AdminAs(admin).PatchAsync($"/v1/users/{admin.Id}/disable", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.ErrorCodesAsync()).Should().Contain(AccountErrors.CannotDisableSelf);
        (await factory.ReloadUserAsync("adm-self")).Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task Resetting_the_MFA_clears_the_credentials_and_forces_a_password_change()
    {
        var user = await factory.CreateUserAsync("adm-mfa");
        await factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var mfa = services.GetRequiredService<TotpMfaService>();
            var tracked = await db.Users.SingleAsync(item => item.Id == user.Id, Ct);
            mfa.CompleteEnrollment(tracked, TotpMfaService.ComputeCode(mfa.BeginEnrollment(tracked)!.Secret, factory.Clock.Now)).Should().NotBeNull();
            await db.SaveChangesAsync(Ct);
            return 0;
        });
        var client = factory.CreateAdminClient();

        var response = await client.PatchAsync($"/v1/users/{user.Id}/mfa/reset", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var stored = await factory.ReloadUserAsync("adm-mfa");
        stored.MfaEnabled.Should().BeFalse();
        stored.MfaRecoveryCodesJson.Should().BeNull();
        stored.MustChangePassword.Should().BeTrue();
        (await client.PatchAsync($"/v1/users/{Guid.NewGuid()}/mfa/reset", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
