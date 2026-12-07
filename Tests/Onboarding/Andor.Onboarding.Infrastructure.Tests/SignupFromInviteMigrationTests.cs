using Andor.Onboarding.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Andor.Onboarding.Infrastructure.Tests;

/// <summary>Epic #278: a sign-up records its origin (existing rows are "self") and the invite of an invite sign-up.</summary>
public class SignupFromInviteMigrationTests
{
    [Fact]
    public void Up_AddsTheOrigin_DefaultSelf_AndTheOptionalInvite()
    {
        var added = new SignupFromInvite().UpOperations.OfType<AddColumnOperation>().ToList();

        added.Should().HaveCount(2).And.OnlyContain(c => c.Schema == "Onboarding" && c.Table == "SignupRequest");
        var origin = added.Single(c => c.Name == "Origin");
        (origin.IsNullable, origin.DefaultValue, origin.MaxLength).Should().Be((false, (object)"self", (int?)16));
        added.Single(c => c.Name == "InviteId").IsNullable.Should().BeTrue();
    }

    [Fact]
    public void Down_DropsBothColumns()
    {
        new SignupFromInvite().DownOperations.OfType<DropColumnOperation>().Select(o => o.Name)
            .Should().BeEquivalentTo("Origin", "InviteId");
    }
}
