using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Identity.Tests;

public sealed class ExternalSignInTests
{
    private const string Provider = "entra";
    private const string Issuer = "https://login.example.test/tenant/v2.0";

    [Fact]
    public async Task LowestPriorityMappingWins()
    {
        using var db = AccountFixture.Database();
        await SetupAsync(db, enabled: true, ("staff", IdentityGroups.Users, 20), ("finance", "Financeiro", 10));
        var service = Service(db);

        var user = await service.SignInAsync(Provider, Issuer, "subject-1", ["staff", "finance"], "Ana", "ana@example.test", default);

        user.Should().NotBeNull();
        user!.Group.Should().Be("Financeiro");
        user.IsExternal.Should().BeTrue();
        user.ExternalKey.Should().Be(ExternalSignInService.ExternalKey(Provider, Issuer, "subject-1"));
        user.FullName.Should().Be("Ana");
    }

    [Fact]
    public async Task SignInIsDeniedWhenNoMappingMatches()
    {
        using var db = AccountFixture.Database();
        await SetupAsync(db, enabled: true, ("staff", IdentityGroups.Users, 10));

        var user = await Service(db).SignInAsync(Provider, Issuer, "subject-1", ["guests"], null, null, default);

        user.Should().BeNull();
        (await db.Users.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SignInIsDeniedWhenProviderIsDisabled()
    {
        using var db = AccountFixture.Database();
        await SetupAsync(db, enabled: false, ("staff", IdentityGroups.Users, 10));

        var user = await Service(db).SignInAsync(Provider, Issuer, "subject-1", ["staff"], null, null, default);

        user.Should().BeNull();
    }

    [Fact]
    public async Task MappingToAnAdministratorGroupMakesTheAccountAnAdministrator()
    {
        using var db = AccountFixture.Database();
        await SetupAsync(db, enabled: true, ("admins", IdentityGroups.Admin, 10));

        var user = await Service(db).SignInAsync(Provider, Issuer, "subject-1", ["admins"], null, null, default);

        user.Should().NotBeNull();
        user!.GroupNames.Should().BeEquivalentTo([IdentityGroups.Users, IdentityGroups.Admin]);
        AccountFixture.Options().IsAdministrator(user).Should().BeTrue();
    }

    [Fact]
    public async Task GroupChangeRotatesTheSecurityStamp()
    {
        using var db = AccountFixture.Database();
        await SetupAsync(db, enabled: true, ("staff", IdentityGroups.Users, 20), ("finance", "Financeiro", 10));
        var service = Service(db);
        var first = await service.SignInAsync(Provider, Issuer, "subject-1", ["staff"], null, null, default);
        var stamp = first!.SecurityStamp;

        var second = await service.SignInAsync(Provider, Issuer, "subject-1", ["staff", "finance"], null, null, default);

        second!.Id.Should().Be(first.Id);
        second.Group.Should().Be("Financeiro");
        second.SecurityStamp.Should().NotBe(stamp);
    }

    [Fact]
    public async Task ExternalAccountsCannotUsePasswords()
    {
        using var db = AccountFixture.Database();
        await SetupAsync(db, enabled: true, ("staff", IdentityGroups.Users, 10));
        var user = await Service(db).SignInAsync(Provider, Issuer, "subject-1", ["staff"], null, null, default);
        var accounts = AccountFixture.Service(db, AccountFixture.Clock());

        var (status, _) = await accounts.CheckPasswordAsync(user!.UserName, "", default);
        var reset = await accounts.ResetPasswordAsync(user.Id, AccountFixture.StrongPassword, false, default);

        status.Should().NotBe(PasswordCheckStatus.Succeeded);
        reset.Outcome.Should().Be(AccountOutcome.Conflict);
        reset.Errors.Should().Contain(AccountErrors.ExternalAccount);
    }

    private static ExternalSignInService Service(AppDbContext db)
        => new(db, AccountFixture.Clock());

    private static async Task SetupAsync(AppDbContext db, bool enabled, params (string External, string Andor, int Priority)[] mappings)
    {
        db.ExternalProviderStates.Add(new ExternalProviderState { Provider = Provider, Enabled = enabled });
        foreach (var (external, andor, priority) in mappings)
        {
            db.ExternalGroupMappings.Add(new ExternalGroupMapping
            {
                Id = Guid.NewGuid(), Provider = Provider, ExternalGroup = external, AndorGroup = andor, Priority = priority,
            });
        }

        await db.SaveChangesAsync();
    }
}
