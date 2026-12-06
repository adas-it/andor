using System.Net;
using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.Tests;

/// <summary>Maintenance of external identity providers and their group mappings through the administration API.</summary>
public sealed class ExternalProvidersApiTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Secret = "s3cret-value-123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ExternalProviderRequest Provider(string key, string name = "Example IdP", string authority = "https://idp.example.test/tenant")
        => new() { Key = key, Name = name, Authority = authority, ClientId = "client-id", ClientSecret = Secret };

    private async Task<HttpClient> CreateProviderAsync(string key, HttpClient? client = null)
    {
        client ??= factory.CreateAdminClient();
        (await client.PostJsonAsync("/v1/external-providers", Provider(key))).StatusCode.Should().Be(HttpStatusCode.Created);
        return client;
    }

    private Task<List<AuditEntry>> AuditOfAsync(string action, string? target = null)
        => factory.InScopeAsync(async services => await services.GetRequiredService<AppDbContext>().AuditEntries.AsNoTracking()
            .Where(entry => entry.Action == action && (target == null || entry.TargetId == target)).ToListAsync(Ct));

    [Fact]
    public async Task A_created_provider_is_disabled_shows_its_callback_and_never_returns_the_secret()
    {
        var client = factory.CreateAdminClient();

        var created = await client.PostJsonAsync("/v1/external-providers", Provider("ep-create"));

        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadAsStringAsync(Ct);
        body.Should().NotContain(Secret);
        var item = IdentityHostExtensions.ParseEnvelope<ExternalProviderResponse>(body).Data!;
        item.Should().BeEquivalentTo(new ExternalProviderResponse(
            "ep-create", "Example IdP", "https://idp.example.test/tenant", "groups", false, "client-id",
            "https://localhost/signin-external/ep-create"));
        var listed = (await (await client.GetAsync("/v1/external-providers", Ct)).ReadEnvelopeAsync<IReadOnlyList<ExternalProviderResponse>>()).Data!;
        listed.Should().ContainSingle(provider => provider.Key == "ep-create");
        (await AuditOfAsync(AuditActions.ProviderCreated, "ep-create")).Should().ContainSingle()
            .Which.Outcome.Should().Be(AuditOutcomes.Success);
    }

    [Fact]
    public async Task Invalid_and_duplicate_providers_are_rejected_and_audited()
    {
        var client = await CreateProviderAsync("ep-dup");

        var duplicate = await client.PostJsonAsync("/v1/external-providers", Provider("ep-dup"));
        var badAuthority = await client.PostJsonAsync("/v1/external-providers", Provider("ep-bad", authority: "http://idp.example.test"));
        var badKey = await client.PostJsonAsync("/v1/external-providers", Provider("bad key!"));
        var noSecret = await client.PostJsonAsync("/v1/external-providers", new ExternalProviderRequest
        {
            Key = "ep-nosecret", Name = "n", Authority = "https://idp.example.test", ClientId = "c",
        });

        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await duplicate.ErrorCodesAsync()).Should().Contain(AccountErrors.ProviderKeyTaken);
        badAuthority.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badAuthority.ErrorCodesAsync()).Should().Contain(AccountErrors.InvalidProviderAuthority);
        (await badKey.ErrorCodesAsync()).Should().Contain(AccountErrors.InvalidProviderKey);
        (await noSecret.ErrorCodesAsync()).Should().Contain(AccountErrors.ProviderSecretRequired);
        (await AuditOfAsync(AuditActions.ProviderCreated, "ep-bad")).Should().ContainSingle()
            .Which.Outcome.Should().Be(AuditOutcomes.Failure);
    }

    [Fact]
    public async Task Updating_a_provider_changes_its_settings_and_revokes_its_sessions()
    {
        var client = await CreateProviderAsync("ep-update");
        var linked = await SignInExternalAsync("ep-update", "sub-update", "ops");
        var before = linked.SecurityStamp;

        var updated = await client.PutJsonAsync("/v1/external-providers/ep-update/settings", new ExternalProviderRequest
        {
            Name = "Renamed", Authority = "https://idp2.example.test", ClientId = "client-2", GroupClaim = "roles",
        });
        var missing = await client.PutJsonAsync("/v1/external-providers/ep-missing/settings", Provider("ep-missing"));

        updated.StatusCode.Should().Be(HttpStatusCode.NoContent);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var listed = (await (await client.GetAsync("/v1/external-providers", Ct)).ReadEnvelopeAsync<IReadOnlyList<ExternalProviderResponse>>()).Data!;
        listed.Single(item => item.Key == "ep-update").Should().Match<ExternalProviderResponse>(
            item => item.Name == "Renamed" && item.Authority == "https://idp2.example.test" && item.GroupClaim == "roles" && item.ClientId == "client-2");
        (await factory.ReloadUserAsync(linked.UserName)).SecurityStamp.Should().NotBe(before);
    }

    [Fact]
    public async Task Enabling_and_disabling_a_provider_is_audited_and_disabling_revokes_its_sessions()
    {
        var client = await CreateProviderAsync("ep-state");
        var linked = await SignInExternalAsync("ep-state", "sub-state", "ops");

        (await client.PutJsonAsync("/v1/external-providers/ep-state", new ExternalProviderStateRequest(true))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var enabled = (await (await client.GetAsync("/v1/external-providers", Ct)).ReadEnvelopeAsync<IReadOnlyList<ExternalProviderResponse>>()).Data!;
        enabled.Single(item => item.Key == "ep-state").Enabled.Should().BeTrue();

        (await client.PutJsonAsync("/v1/external-providers/ep-state", new ExternalProviderStateRequest(false))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await factory.ReloadUserAsync(linked.UserName)).SecurityStamp.Should().NotBe(linked.SecurityStamp);
        (await client.PutJsonAsync("/v1/external-providers/ep-none", new ExternalProviderStateRequest(true))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuditOfAsync(AuditActions.ProviderEnabled, "ep-state")).Should().NotBeEmpty();
        (await AuditOfAsync(AuditActions.ProviderDisabled, "ep-state")).Should().ContainSingle();
    }

    [Fact]
    public async Task Mappings_are_created_updated_deleted_and_listed_in_priority_order()
    {
        var client = await CreateProviderAsync("ep-map");

        var first = await client.PostJsonAsync("/v1/external-providers/ep-map/mappings", new ExternalGroupMappingRequest { ExternalGroup = "staff", AndorGroup = IdentityGroups.Users, Priority = 20 });
        var second = await client.PostJsonAsync("/v1/external-providers/ep-map/mappings", new ExternalGroupMappingRequest { ExternalGroup = "interns", AndorGroup = IdentityGroups.Users, Priority = 10 });
        var duplicate = await client.PostJsonAsync("/v1/external-providers/ep-map/mappings", new ExternalGroupMappingRequest { ExternalGroup = "staff", AndorGroup = IdentityGroups.Users });
        var unknownGroup = await client.PostJsonAsync("/v1/external-providers/ep-map/mappings", new ExternalGroupMappingRequest { ExternalGroup = "x", AndorGroup = "Nobody" });
        var unknownProvider = await client.PostJsonAsync("/v1/external-providers/ep-none/mappings", new ExternalGroupMappingRequest { ExternalGroup = "x", AndorGroup = IdentityGroups.Users });

        first.StatusCode.Should().Be(HttpStatusCode.Created);
        second.StatusCode.Should().Be(HttpStatusCode.Created);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await duplicate.ErrorCodesAsync()).Should().Contain(AccountErrors.DuplicateMapping);
        unknownGroup.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await unknownGroup.ErrorCodesAsync()).Should().Contain(AccountErrors.InvalidMappingGroup);
        unknownProvider.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var firstId = (await first.ReadEnvelopeAsync<ExternalGroupMappingResponse>()).Data!.Id;
        (await client.PutJsonAsync($"/v1/external-providers/ep-map/mappings/{firstId}", new ExternalGroupMappingRequest { ExternalGroup = "employees", AndorGroup = IdentityGroups.Users, Priority = 5 }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PutJsonAsync($"/v1/external-providers/ep-map/mappings/{Guid.NewGuid()}", new ExternalGroupMappingRequest { ExternalGroup = "z", AndorGroup = IdentityGroups.Users }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var listed = (await (await client.GetAsync("/v1/external-providers/ep-map/mappings", Ct)).ReadEnvelopeAsync<ExternalGroupMappingsResponse>()).Data!;
        listed.Mappings.Select(item => item.ExternalGroup).Should().Equal("employees", "interns");
        listed.Groups.Select(group => group.Name).Should().Contain([IdentityGroups.Admin, IdentityGroups.Users]);
        listed.AdministratorGroups.Should().Equal(IdentityGroups.Admin);
        (await client.GetAsync("/v1/external-providers/ep-none/mappings", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await client.DeleteAsync($"/v1/external-providers/ep-map/mappings/{firstId}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.DeleteAsync($"/v1/external-providers/ep-map/mappings/{firstId}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuditOfAsync(AuditActions.MappingCreated)).Should().Contain(entry => entry.TargetName == "ep-map");
        (await AuditOfAsync(AuditActions.MappingUpdated, firstId.ToString("D"))).Should().ContainSingle();
        (await AuditOfAsync(AuditActions.MappingDeleted, firstId.ToString("D"))).Should().ContainSingle();
    }

    [Fact]
    public async Task Only_a_verified_administrator_manages_mappings_to_an_administrator_group()
    {
        var tokenOnly = await CreateProviderAsync("ep-admin-map");
        var admin = await factory.CreateUserAsync("ep-admin", IdentityGroups.Admin);
        var verified = factory.AdminAs(admin);
        var request = new ExternalGroupMappingRequest { ExternalGroup = "root", AndorGroup = IdentityGroups.Admin, Priority = 1 };

        var denied = await tokenOnly.PostJsonAsync("/v1/external-providers/ep-admin-map/mappings", request);
        var created = await verified.PostJsonAsync("/v1/external-providers/ep-admin-map/mappings", request);
        var id = (await created.ReadEnvelopeAsync<ExternalGroupMappingResponse>()).Data!.Id;
        var movedAway = await tokenOnly.PutJsonAsync($"/v1/external-providers/ep-admin-map/mappings/{id}", new ExternalGroupMappingRequest { ExternalGroup = "root", AndorGroup = IdentityGroups.Users });
        var deleteDenied = await tokenOnly.DeleteAsync($"/v1/external-providers/ep-admin-map/mappings/{id}", Ct);
        var providerDeleteDenied = await tokenOnly.DeleteAsync("/v1/external-providers/ep-admin-map", Ct);

        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await denied.ErrorCodesAsync()).Should().Contain(AccountErrors.GroupManagementForbidden);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        movedAway.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        deleteDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        providerDeleteDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuditOfAsync(AuditActions.MappingDeleted, id.ToString("D"))).Should().ContainSingle()
            .Which.Outcome.Should().Be(AuditOutcomes.Denied);

        (await verified.DeleteAsync("/v1/external-providers/ep-admin-map", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Deleting_a_provider_removes_it_with_its_mappings_and_unknown_ones_are_not_found()
    {
        var client = await CreateProviderAsync("ep-delete");
        await client.PostJsonAsync("/v1/external-providers/ep-delete/mappings", new ExternalGroupMappingRequest { ExternalGroup = "g", AndorGroup = IdentityGroups.Users });

        var deleted = await client.DeleteAsync("/v1/external-providers/ep-delete", Ct);
        var again = await client.DeleteAsync("/v1/external-providers/ep-delete", Ct);

        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        again.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var listed = (await (await client.GetAsync("/v1/external-providers", Ct)).ReadEnvelopeAsync<IReadOnlyList<ExternalProviderResponse>>()).Data!;
        listed.Should().NotContain(item => item.Key == "ep-delete");
        (await client.GetAsync("/v1/external-providers/ep-delete/mappings", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_mapping_test_reports_which_rules_match_without_changing_anything()
    {
        var client = await CreateProviderAsync("ep-preview");
        await client.PostJsonAsync("/v1/external-providers/ep-preview/mappings", new ExternalGroupMappingRequest { ExternalGroup = "staff", AndorGroup = IdentityGroups.Users, Priority = 1 });

        var granted = (await (await client.PostJsonAsync("/v1/external-providers/ep-preview/mappings/test", new ExternalMappingTestRequest { Groups = ["staff", "other"] }))
            .ReadEnvelopeAsync<ExternalMappingTestResponse>()).Data!;
        var denied = (await (await client.PostJsonAsync("/v1/external-providers/ep-preview/mappings/test", new ExternalMappingTestRequest { Groups = ["other"] }))
            .ReadEnvelopeAsync<ExternalMappingTestResponse>()).Data!;
        var missing = await client.PostJsonAsync("/v1/external-providers/ep-none/mappings/test", new ExternalMappingTestRequest { Groups = ["staff"] });

        granted.Granted.Should().BeTrue();
        granted.PrimaryGroup.Should().Be(IdentityGroups.Users);
        granted.Trace.Should().ContainSingle().Which.Matched.Should().BeTrue();
        denied.Granted.Should().BeFalse();
        denied.Trace.Should().ContainSingle().Which.Matched.Should().BeFalse();
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_login_page_offers_only_enabled_providers()
    {
        var client = await CreateProviderAsync("ep-login-on", factory.CreateAdminClient());
        await client.PostJsonAsync("/v1/external-providers", Provider("ep-login-off", "Hidden Provider"));
        await client.PostJsonAsync("/v1/external-providers", Provider("ep-login-on2", "Visible Provider"));
        await client.PutJsonAsync("/v1/external-providers/ep-login-on2", new ExternalProviderStateRequest(true));

        var page = await new BrowserSession(factory.CreateBrowser()).GetAsync("/account/login");

        var html = await BrowserSession.BodyAsync(page);
        html.Should().Contain("Visible Provider").And.NotContain("Hidden Provider");
    }

    private async Task<ApplicationUser> SignInExternalAsync(string provider, string subject, string group)
    {
        var admin = factory.CreateAdminClient();
        await admin.PutJsonAsync($"/v1/external-providers/{provider}", new ExternalProviderStateRequest(true));
        await admin.PostJsonAsync($"/v1/external-providers/{provider}/mappings", new ExternalGroupMappingRequest { ExternalGroup = group, AndorGroup = IdentityGroups.Users });
        return (await factory.InScopeAsync(async services => await services.GetRequiredService<ExternalSignInService>()
            .SignInAsync(provider, "https://idp.example.test/tenant", subject, [group], "External Person", $"{subject}@example.test", Ct)))!;
    }
}
