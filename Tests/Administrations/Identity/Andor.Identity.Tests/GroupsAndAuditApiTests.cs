using System.Net;
using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

/// <summary>Groups, membership changes, the audit trail and the client registrations, over HTTP.</summary>
public sealed class GroupsAndAuditApiTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Groups_are_listed_with_the_administrator_marker()
    {
        var response = await factory.CreateAdminClient().GetAsync("/v1/groups", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var groups = (await response.ReadEnvelopeAsync<IReadOnlyList<GroupResponse>>()).Data!;
        groups.Should().Contain(new GroupResponse(IdentityGroups.Admin, "Platform administrators.", true, true));
        groups.Should().Contain(new GroupResponse(IdentityGroups.Users, "Default group of every account.", true, false));
    }

    [Fact]
    public async Task A_users_memberships_are_listed_and_an_unknown_user_is_not_found()
    {
        var user = await factory.CreateUserAsync("grp-list");
        var client = factory.CreateAdminClient();

        var memberships = (await (await client.GetAsync($"/v1/users/{user.Id}/groups", Ct)).ReadEnvelopeAsync<UserGroupsResponse>()).Data!;
        var missing = await client.GetAsync($"/v1/users/{Guid.NewGuid()}/groups", Ct);

        memberships.UserId.Should().Be(user.Id);
        memberships.Groups.Should().ContainSingle().Which.Should().Match<UserGroupMembershipResponse>(
            item => item.Group == IdentityGroups.Users && item.Source == UserGroupSources.System);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await missing.ErrorCodesAsync()).Should().Contain(AccountErrors.UserNotFound);
    }

    [Fact]
    public async Task A_verified_administrator_adds_and_removes_an_administrator_membership()
    {
        var admin = await factory.CreateUserAsync("grp-admin", IdentityGroups.Admin);
        var target = await factory.CreateUserAsync("grp-target");
        var client = factory.AdminAs(admin);

        var added = await client.PutAsync($"/v1/users/{target.Id}/groups/Admin", null, Ct);

        added.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var promoted = await factory.ReloadUserAsync("grp-target");
        promoted.IsInGroup(IdentityGroups.Admin).Should().BeTrue();
        promoted.Memberships.Should().Contain(item => item.Group == IdentityGroups.Admin && item.Source == UserGroupSources.Administrator);
        promoted.SecurityStamp.Should().NotBe(target.SecurityStamp);

        var removed = await client.DeleteAsync($"/v1/users/{target.Id}/groups/Admin", Ct);

        removed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await factory.ReloadUserAsync("grp-target")).IsInGroup(IdentityGroups.Admin).Should().BeFalse();
    }

    [Fact]
    public async Task Membership_changes_are_refused_for_a_token_without_an_administrator_account()
    {
        var target = await factory.CreateUserAsync("grp-refused");

        var response = await factory.CreateAdminClient().PutAsync($"/v1/users/{target.Id}/groups/Admin", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.ErrorCodesAsync()).Should().Contain(AccountErrors.GroupManagementForbidden);
        (await factory.ReloadUserAsync("grp-refused")).IsInGroup(IdentityGroups.Admin).Should().BeFalse();
    }

    [Fact]
    public async Task Membership_changes_report_invalid_requests()
    {
        var admin = await factory.CreateUserAsync("grp-admin2", IdentityGroups.Admin);
        var target = await factory.CreateUserAsync("grp-target2");
        var client = factory.AdminAs(admin);

        (await client.PutAsync($"/v1/users/{target.Id}/groups/Nobody", null, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsync($"/v1/users/{admin.Id}/groups/Users", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.DeleteAsync($"/v1/users/{target.Id}/groups/Users", Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.PutAsync($"/v1/users/{Guid.NewGuid()}/groups/Users", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_audit_trail_lists_account_events_newest_first_with_the_filters_applied()
    {
        var admin = await factory.CreateUserAsync("aud-admin", IdentityGroups.Admin);
        var client = factory.AdminAs(admin);
        await client.PostJsonAsync("/v1/users", new CreateLocalUserRequest
        {
            FullName = "Audited", UserName = "aud-created", Email = "aud-created@example.test", GroupId = IdentityGroups.Users,
            Password = AccountFixture.StrongPassword,
        });
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await client.PostJsonAsync("/v1/users", new CreateLocalUserRequest
        {
            FullName = "Audited", UserName = "aud-created", Email = "aud-created@example.test", GroupId = IdentityGroups.Users,
            Password = AccountFixture.StrongPassword,
        });

        var response = await client.GetAsync("/v1/audit?category=account&search=aud-created", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await response.ReadEnvelopeAsync<AuditListResponse>()).Data!;
        page.Total.Should().Be(2);
        page.Items.Select(item => item.Outcome).Should().Equal(AuditOutcomes.Failure, AuditOutcomes.Success);
        page.Items.Should().OnlyContain(item => item.Action == AuditActions.UserCreated && item.ActorId == admin.Id && item.ActorName == "aud-admin"
            && item.OccurredAt.Kind == DateTimeKind.Utc);
        page.Items[0].OccurredAt.Should().BeAfter(page.Items[1].OccurredAt);
        page.Categories.Should().BeEquivalentTo(AuditCategories.All);
        page.Outcomes.Should().BeEquivalentTo(AuditOutcomes.All);

        var failures = (await (await client.GetAsync("/v1/audit?search=aud-created&outcome=failure&pageSize=1", Ct)).ReadEnvelopeAsync<AuditListResponse>()).Data!;
        failures.Items.Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcomes.Failure);
        (await client.GetAsync("/v1/audit?pageSize=0", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Client_registrations_are_listed_without_secrets()
    {
        var response = await factory.CreateAdminClient().GetAsync("/v1/client-applications", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var clients = (await response.ReadEnvelopeAsync<ClientApplicationsResponse>()).Data!.Items;
        var portal = clients.Single(item => item.ClientId == "andor-admin-web");
        portal.ClientType.Should().Be("confidential");
        portal.GrantTypes.Should().Contain("authorization_code");
        portal.Scopes.Should().Contain("users.admin");
        portal.UsesPkce.Should().BeTrue();
        portal.RedirectUris.Should().NotBeEmpty();
        portal.PostLogoutRedirectUris.Should().NotBeEmpty();
        var kenobi = clients.Single(item => item.ClientId == "kenobi");
        kenobi.GrantTypes.Should().Contain(["password", "refresh_token"]);
        kenobi.ClientType.Should().Be("public");
        clients.Select(item => item.DisplayName).Should().BeInAscendingOrder(StringComparer.OrdinalIgnoreCase);
    }
}
