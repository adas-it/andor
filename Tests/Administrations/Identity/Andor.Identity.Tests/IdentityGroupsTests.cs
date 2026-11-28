using System.Security.Claims;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Andor.Identity.Tests;

public sealed class IdentityGroupsTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    // ---- startup seed -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Seed_creates_the_Admin_and_Users_groups()
    {
        await using var db = await AccountFixture.SeededDatabaseAsync(AccountFixture.Clock());

        var groups = await db.Groups.Select(group => group.Name).ToListAsync();

        groups.Should().Contain([IdentityGroups.Admin, IdentityGroups.Users]);
        (await db.Groups.SingleAsync(group => group.Name == IdentityGroups.Users)).IsSystem.Should().BeTrue();
    }

    [Fact]
    public async Task Only_configured_administrator_groups_are_reported_as_administrator()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var groups = AccountFixture.Groups(db, clock);

        groups.IsAdministratorGroup(IdentityGroups.Admin).Should().BeTrue();
        groups.IsAdministratorGroup("admin").Should().BeTrue();
        groups.IsAdministratorGroup("Administrador Senior").Should().BeFalse("the former groups are merged into Admin");
        groups.IsAdministratorGroup(IdentityGroups.Users).Should().BeFalse();
        groups.IsAdministratorGroup(null).Should().BeFalse();
    }

    [Fact]
    public async Task Seed_is_idempotent()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        _ = await AccountFixture.CreateAsync(accounts, "maria");
        var groups = AccountFixture.Groups(db, clock);

        await groups.SeedAsync(Ct);
        await groups.SeedAsync(Ct);

        (await db.Groups.CountAsync(group => group.Name == IdentityGroups.Admin)).Should().Be(1);
        (await db.Groups.CountAsync(group => group.Name == IdentityGroups.Users)).Should().Be(1);
        (await db.UserGroups.CountAsync(m => m.Group == IdentityGroups.Users)).Should().Be(1);
    }

    [Fact]
    public async Task Seed_migrates_the_former_single_group_into_memberships()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var legacyAdmin = new ApplicationUser { Id = Guid.NewGuid(), UserName = "old-admin", PasswordHash = "x", Group = "Administrador Senior" };
        var legacyUser = new ApplicationUser { Id = Guid.NewGuid(), UserName = "old-user", PasswordHash = "x", Group = IdentityGroups.LegacyUser };
        db.Users.AddRange(legacyAdmin, legacyUser);
        await db.SaveChangesAsync();

        await AccountFixture.Groups(db, clock).SeedAsync(Ct);

        var groups = AccountFixture.Groups(db, clock);
        (await groups.GetGroupNamesAsync(legacyAdmin.Id, Ct)).Should()
            .BeEquivalentTo([IdentityGroups.Users, IdentityGroups.Admin]);
        (await groups.GetGroupNamesAsync(legacyUser.Id, Ct)).Should().BeEquivalentTo([IdentityGroups.Users]);
        legacyUser.Group.Should().Be(IdentityGroups.Users);
        AccountFixture.Options().IsAdministrator((await db.Users.Include(u => u.Memberships).SingleAsync(u => u.Id == legacyAdmin.Id)))
            .Should().BeTrue();
    }

    [Fact]
    public async Task Seed_merges_the_former_administrator_groups_into_Admin()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var now = DateTime.UtcNow;
        var migrated = new ApplicationUser { Id = Guid.NewGuid(), UserName = "senior", PasswordHash = "x", Group = "Administrador Senior" };
        migrated.AddMembership(IdentityGroups.Users, UserGroupSources.System, now);
        migrated.AddMembership("Administrador Senior", UserGroupSources.Legacy, now);
        migrated.AddMembership("Administrador", UserGroupSources.Administrator, now);
        db.Users.Add(migrated);
        db.Groups.AddRange(new IdentityGroup { Name = "Administrador" }, new IdentityGroup { Name = "Administrador Senior" });
        db.ExternalGroupMappings.Add(new ExternalGroupMapping
            { Id = Guid.NewGuid(), Provider = "entra", ExternalGroup = "admins", AndorGroup = "Administrador", Priority = 1 });
        await db.SaveChangesAsync();

        await AccountFixture.Groups(db, clock).SeedAsync(Ct);

        var groups = AccountFixture.Groups(db, clock);
        (await groups.GetGroupNamesAsync(migrated.Id, Ct)).Should().BeEquivalentTo([IdentityGroups.Users, IdentityGroups.Admin]);
        (await db.Groups.Select(group => group.Name).ToListAsync()).Should().NotContain(IdentityGroups.LegacyAdministrators);
        (await db.ExternalGroupMappings.SingleAsync()).AndorGroup.Should().Be(IdentityGroups.Admin);
        AccountFixture.Options().IsAdministrator(await db.Users.Include(u => u.Memberships).SingleAsync(u => u.Id == migrated.Id))
            .Should().BeTrue("nobody loses administration in the merge");
    }

    // ---- automatic membership -----------------------------------------------------------------------------------

    [Fact]
    public async Task New_local_accounts_belong_to_Users()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var user = await AccountFixture.CreateAsync(AccountFixture.Service(db, clock), "maria");

        (await AccountFixture.Groups(db, clock).GetGroupNamesAsync(user.Id, Ct)).Should().BeEquivalentTo([IdentityGroups.Users]);
        user.Memberships.Should().ContainSingle(m => m.Source == UserGroupSources.System);
    }

    [Fact]
    public async Task An_account_created_as_administrator_belongs_to_Users_and_Admin()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var admin = await AccountFixture.CreateAsync(AccountFixture.Service(db, clock), "root", IdentityGroups.Admin);

        admin.GroupNames.Should().BeEquivalentTo([IdentityGroups.Users, IdentityGroups.Admin]);
    }

    // ---- administrator operations and privilege escalation --------------------------------------------------------

    [Fact]
    public async Task An_administrator_adds_and_removes_group_membership()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;
        var groups = AccountFixture.Groups(db, clock);
        var stamp = user.SecurityStamp;

        (await groups.AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct)).Succeeded.Should().BeTrue();

        (await groups.GetGroupNamesAsync(user.Id, Ct)).Should().Contain(IdentityGroups.Admin);
        user.SecurityStamp.Should().NotBe(stamp, "sessions end so the next authorization reads the new groups");
        (await groups.GetMembershipsAsync(user.Id, Ct))!.Should()
            .Contain(m => m.Group == IdentityGroups.Admin && m.Source == UserGroupSources.Administrator);

        (await groups.RemoveAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct)).Succeeded.Should().BeTrue();
        (await groups.GetGroupNamesAsync(user.Id, Ct)).Should().BeEquivalentTo([IdentityGroups.Users]);
    }

    [Fact]
    public async Task Adding_an_existing_membership_changes_nothing()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;
        var groups = AccountFixture.Groups(db, clock);
        await groups.AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);
        var stamp = user.SecurityStamp;

        (await groups.AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct)).Succeeded.Should().BeTrue();

        user.SecurityStamp.Should().Be(stamp);
        user.Memberships.Count(m => m.Group == IdentityGroups.Admin).Should().Be(1);
    }

    [Fact]
    public async Task An_ordinary_user_cannot_make_themselves_an_administrator()
    {
        var (db, clock, _, user) = await ArrangeAsync();
        await using var dbScope = db;
        var groups = AccountFixture.Groups(db, clock);

        var result = await groups.AddAsync(user.Id, user.Id, IdentityGroups.Admin, Ct);

        result.Outcome.Should().Be(AccountOutcome.Forbidden);
        result.Errors.Should().Equal(AccountErrors.GroupManagementForbidden);
        (await groups.GetGroupNamesAsync(user.Id, Ct)).Should().BeEquivalentTo([IdentityGroups.Users]);
    }

    [Fact]
    public async Task An_ordinary_user_cannot_change_the_groups_of_another_user()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;
        var other = await AccountFixture.CreateAsync(AccountFixture.Service(db, clock), "pedro");
        var groups = AccountFixture.Groups(db, clock);

        (await groups.AddAsync(user.Id, other.Id, IdentityGroups.Admin, Ct)).Outcome.Should().Be(AccountOutcome.Forbidden);
        (await groups.RemoveAsync(user.Id, admin.Id, IdentityGroups.Admin, Ct)).Outcome.Should().Be(AccountOutcome.Forbidden);
        (await groups.GetGroupNamesAsync(admin.Id, Ct)).Should().Contain(IdentityGroups.Admin);
        (await groups.GetGroupNamesAsync(other.Id, Ct)).Should().BeEquivalentTo([IdentityGroups.Users]);
    }

    [Fact]
    public async Task A_caller_that_is_not_an_account_is_forbidden()
    {
        var (db, clock, _, user) = await ArrangeAsync();
        await using var dbScope = db;

        var result = await AccountFixture.Groups(db, clock).AddAsync(Guid.Empty, user.Id, IdentityGroups.Admin, Ct);

        result.Outcome.Should().Be(AccountOutcome.Forbidden);
    }

    [Fact]
    public async Task A_disabled_administrator_with_a_still_valid_token_cannot_manage_groups()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;
        var accounts = AccountFixture.Service(db, clock);
        var second = await AccountFixture.CreateAsync(accounts, "root2", IdentityGroups.Admin);
        (await accounts.DisableAsync(admin.Id, second.Id, Ct)).Succeeded.Should().BeTrue();

        var result = await AccountFixture.Groups(db, clock).AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);

        result.Outcome.Should().Be(AccountOutcome.Forbidden);
    }

    [Fact]
    public async Task A_user_removed_from_Admin_loses_the_ability_to_manage_groups_immediately()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;
        var groups = AccountFixture.Groups(db, clock);
        await groups.AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);
        var other = await AccountFixture.CreateAsync(AccountFixture.Service(db, clock), "pedro");
        (await groups.AddAsync(user.Id, other.Id, "Users", Ct)).Succeeded.Should().BeTrue();

        await groups.RemoveAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);

        (await groups.AddAsync(user.Id, other.Id, IdentityGroups.Admin, Ct)).Outcome.Should().Be(AccountOutcome.Forbidden);
    }

    [Fact]
    public async Task Administrators_cannot_change_their_own_groups()
    {
        var (db, clock, admin, _) = await ArrangeAsync();
        await using var dbScope = db;
        var groups = AccountFixture.Groups(db, clock);

        var add = await groups.AddAsync(admin.Id, admin.Id, IdentityGroups.Users, Ct);
        var remove = await groups.RemoveAsync(admin.Id, admin.Id, IdentityGroups.Admin, Ct);

        add.Outcome.Should().Be(AccountOutcome.Conflict);
        add.Errors.Should().Equal(AccountErrors.CannotChangeOwnGroups);
        remove.Errors.Should().Equal(AccountErrors.CannotChangeOwnGroups);
        (await groups.GetGroupNamesAsync(admin.Id, Ct)).Should().Contain(IdentityGroups.Admin);
    }

    [Fact]
    public async Task The_default_group_cannot_be_removed()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;

        var result = await AccountFixture.Groups(db, clock).RemoveAsync(admin.Id, user.Id, IdentityGroups.Users, Ct);

        result.Outcome.Should().Be(AccountOutcome.Conflict);
        result.Errors.Should().Equal(AccountErrors.DefaultGroupRequired);
        user.GroupNames.Should().Contain(IdentityGroups.Users);
    }

    [Fact]
    public async Task Unknown_groups_are_rejected()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;

        var result = await AccountFixture.Groups(db, clock).AddAsync(admin.Id, user.Id, "Made-Up", Ct);

        result.Outcome.Should().Be(AccountOutcome.Invalid);
        result.Errors.Should().Equal(AccountErrors.InvalidGroup);
    }

    [Fact]
    public async Task Unknown_target_accounts_are_not_found()
    {
        var (db, clock, admin, _) = await ArrangeAsync();
        await using var dbScope = db;

        var result = await AccountFixture.Groups(db, clock).AddAsync(admin.Id, Guid.NewGuid(), IdentityGroups.Admin, Ct);

        result.Outcome.Should().Be(AccountOutcome.NotFound);
    }

    [Fact]
    public async Task Removing_the_primary_group_falls_back_to_Users()
    {
        var (db, clock, admin, user) = await ArrangeAsync();
        await using var dbScope = db;
        var groups = AccountFixture.Groups(db, clock);
        await groups.AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);
        user.Group = IdentityGroups.Admin;
        await db.SaveChangesAsync();

        await groups.RemoveAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);

        user.Group.Should().Be(IdentityGroups.Users);
        AccountFixture.Options().IsAdministrator(user).Should().BeFalse();
    }

    [Fact]
    public async Task Disabling_the_last_administrator_who_holds_Admin_only_through_a_membership_is_blocked()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var admin = await AccountFixture.CreateAsync(accounts, "root", IdentityGroups.Admin);
        var user = await AccountFixture.CreateAsync(accounts, "maria");
        await AccountFixture.Groups(db, clock).AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);
        user.Group = IdentityGroups.Users;
        (await accounts.DisableAsync(admin.Id, user.Id, Ct)).Succeeded.Should().BeTrue();

        var result = await accounts.DisableAsync(user.Id, admin.Id, Ct);

        result.Errors.Should().Equal(AccountErrors.LastActiveAdministrator);
    }

    // ---- authorization based on groups ---------------------------------------------------------------------------

    [Fact]
    public void Administration_is_decided_by_any_group_not_only_the_primary_one()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "u", Group = IdentityGroups.Users };
        var options = AccountFixture.Options();
        options.IsAdministrator(user).Should().BeFalse();
        options.IsMfaRequired(user).Should().BeFalse();

        user.AddMembership(IdentityGroups.Admin, UserGroupSources.Administrator, DateTime.UtcNow);

        options.IsAdministrator(user).Should().BeTrue();
        options.IsMfaRequired(user).Should().BeTrue("administrators must use MFA whichever group carries the role");
    }

    [Fact]
    public void Principals_are_matched_on_the_groups_claim_and_on_legacy_role_claims()
    {
        var withGroups = Principal((IdentityGroups.ClaimType, IdentityGroups.Admin));
        var withRole = Principal((Claims.Role, IdentityGroups.Admin));
        var ordinary = Principal((IdentityGroups.ClaimType, IdentityGroups.Users), (Claims.Role, IdentityGroups.Users));
        var administrators = new[] { IdentityGroups.Admin };

        GroupClaims.IsInAnyGroup(withGroups, administrators).Should().BeTrue();
        GroupClaims.IsInAnyGroup(withRole, administrators).Should().BeTrue();
        GroupClaims.IsInAnyGroup(ordinary, administrators).Should().BeFalse();
    }

    // ---- claims ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_session_principal_carries_every_group()
    {
        var (db, _, admin, _) = await ArrangeAsync();
        await using var dbScope = db;

        var principal = AccountAuthentication.CreateSessionPrincipal(admin, mfaVerified: true);

        principal.FindAll(IdentityGroups.ClaimType).Select(c => c.Value)
            .Should().BeEquivalentTo([IdentityGroups.Users, IdentityGroups.Admin]);
        principal.FindAll(Claims.Role).Select(c => c.Value)
            .Should().BeEquivalentTo([IdentityGroups.Users, IdentityGroups.Admin]);
    }

    [Fact]
    public void Replacing_group_claims_drops_stale_groups_and_sets_destinations()
    {
        var identity = new ClaimsIdentity("test", Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(Claims.Subject, "1"));
        identity.AddClaim(new Claim(Claims.Role, IdentityGroups.Admin));
        identity.AddClaim(new Claim(IdentityGroups.ClaimType, IdentityGroups.Admin));

        GroupClaims.Replace(identity, [IdentityGroups.Users], Destinations.AccessToken, Destinations.IdentityToken);

        identity.FindAll(IdentityGroups.ClaimType).Select(c => c.Value).Should().Equal(IdentityGroups.Users);
        identity.FindAll(Claims.Role).Select(c => c.Value).Should().Equal(IdentityGroups.Users);
        identity.FindFirst(Claims.Subject).Should().NotBeNull();
        identity.FindFirst(IdentityGroups.ClaimType)!.GetDestinations()
            .Should().BeEquivalentTo([Destinations.AccessToken, Destinations.IdentityToken]);
    }

    // ---- external providers -------------------------------------------------------------------------------------

    [Fact]
    public async Task All_matching_mappings_grant_membership_and_the_lowest_priority_is_primary()
    {
        await using var db = AccountFixture.Database();
        await ExternalSetupAsync(db, ("staff", "Financeiro", 20), ("admins", IdentityGroups.Admin, 10));

        var user = await Sign(db).SignInAsync("entra", Issuer, "s1", ["staff", "admins"], null, null, Ct);

        user!.Group.Should().Be(IdentityGroups.Admin);
        user.GroupNames.Should().BeEquivalentTo([IdentityGroups.Users, "Financeiro", IdentityGroups.Admin]);
        user.Memberships.Where(m => m.Group != IdentityGroups.Users)
            .Should().OnlyContain(m => m.Source == UserGroupSources.External("entra"));
    }

    [Fact]
    public async Task Losing_the_external_group_removes_only_the_memberships_the_provider_granted()
    {
        await using var db = AccountFixture.Database();
        await ExternalSetupAsync(db, ("staff", "Financeiro", 20), ("admins", IdentityGroups.Admin, 10));
        var service = Sign(db);
        var user = (await service.SignInAsync("entra", Issuer, "s1", ["staff", "admins"], null, null, Ct))!;
        _ = user.AddMembership("Extra", UserGroupSources.Administrator, DateTime.UtcNow);
        await db.SaveChangesAsync();
        var stamp = user.SecurityStamp;

        var again = (await service.SignInAsync("entra", Issuer, "s1", ["staff"], null, null, Ct))!;

        again.Id.Should().Be(user.Id);
        again.GroupNames.Should().BeEquivalentTo([IdentityGroups.Users, "Financeiro", "Extra"]);
        AccountFixture.Options().IsAdministrator(again).Should().BeFalse();
        again.SecurityStamp.Should().NotBe(stamp);
        (await db.UserGroups.CountAsync(m => m.UserId == user.Id)).Should().Be(3);
    }

    [Fact]
    public async Task External_accounts_are_linked_by_issuer_and_subject_never_by_email()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        await ExternalSetupAsync(db, ("admins", IdentityGroups.Admin, 10));
        var local = await AccountFixture.CreateAsync(AccountFixture.Service(db, clock), "maria");
        var service = Sign(db);

        var first = await service.SignInAsync("entra", Issuer, "s1", ["admins"], "Maria", local.Email, Ct);
        var second = await service.SignInAsync("entra", Issuer, "s2", ["admins"], "Maria", local.Email, Ct);

        first!.Id.Should().NotBe(local.Id);
        second!.Id.Should().NotBe(first.Id);
        (await db.Users.Include(u => u.Memberships).SingleAsync(u => u.Id == local.Id)).GroupNames
            .Should().BeEquivalentTo([IdentityGroups.Users], "a matching e-mail must never elevate a local account");
    }

    [Fact]
    public async Task A_disabled_external_administrator_cannot_sign_in()
    {
        await using var db = AccountFixture.Database();
        await ExternalSetupAsync(db, ("admins", IdentityGroups.Admin, 10));
        var service = Sign(db);
        var user = (await service.SignInAsync("entra", Issuer, "s1", ["admins"], null, null, Ct))!;
        user.Enabled = false;
        await db.SaveChangesAsync();

        (await service.SignInAsync("entra", Issuer, "s1", ["admins"], null, null, Ct)).Should().BeNull();
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/common/v2.0", false)]
    [InlineData("https://login.microsoftonline.com/organizations/v2.0", false)]
    [InlineData("https://login.microsoftonline.com/consumers/v2.0", false)]
    [InlineData("https://login.microsoftonline.com/11111111-2222-3333-4444-555555555555/v2.0", true)]
    [InlineData("https://idp.example.test/realms/andor", true)]
    public void Microsoft_providers_must_name_a_single_tenant(string authority, bool valid)
    {
        var provider = new ExternalProviderConfiguration("entra", "Microsoft", authority, "client", "secret", "groups");

        var problems = ExternalProviders.Problems(provider);

        if (valid)
            problems.Should().NotContain(AccountErrors.InvalidProviderAuthority);
        else
            problems.Should().Contain(AccountErrors.InvalidProviderAuthority);
    }

    // ---- helpers ------------------------------------------------------------------------------------------------

    private const string Issuer = "https://login.microsoftonline.com/tenant-id/v2.0";

    private static async Task<(AppDbContext Db, ManualTimeProvider Clock, ApplicationUser Admin, ApplicationUser User)> ArrangeAsync()
    {
        var clock = AccountFixture.Clock();
        var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var admin = await AccountFixture.CreateAsync(accounts, "root", IdentityGroups.Admin);
        var user = await AccountFixture.CreateAsync(accounts, "maria");
        return (db, clock, admin, user);
    }

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims)
        => new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), "test"));

    private static ExternalSignInService Sign(AppDbContext db) => new(db, AccountFixture.Clock());

    private static async Task ExternalSetupAsync(AppDbContext db, params (string External, string Andor, int Priority)[] mappings)
    {
        db.ExternalProviderStates.Add(new ExternalProviderState { Provider = "entra", Enabled = true });
        foreach (var (external, andor, priority) in mappings)
        {
            db.ExternalGroupMappings.Add(new ExternalGroupMapping
            {
                Id = Guid.NewGuid(), Provider = "entra", ExternalGroup = external, AndorGroup = andor, Priority = priority,
            });
        }

        await db.SaveChangesAsync();
    }
}
