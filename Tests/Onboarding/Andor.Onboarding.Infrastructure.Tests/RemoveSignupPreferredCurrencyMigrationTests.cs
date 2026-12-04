using Andor.Onboarding.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Andor.Onboarding.Infrastructure.Tests;

public class RemoveSignupPreferredCurrencyMigrationTests
{
    [Fact]
    public void Up_DropsOnlyThePreferredCurrencyColumn()
    {
        var operation = new RemoveSignupPreferredCurrency().UpOperations.Should().ContainSingle()
            .Which.Should().BeOfType<DropColumnOperation>().Subject;

        (operation.Schema, operation.Table, operation.Name).Should().Be(("Onboarding", "SignupRequest", "PreferredCurrency"));
    }

    [Fact]
    public void Down_RestoresItAsOptional()
    {
        var operation = new RemoveSignupPreferredCurrency().DownOperations.Should().ContainSingle()
            .Which.Should().BeOfType<AddColumnOperation>().Subject;

        (operation.Name, operation.IsNullable).Should().Be(("PreferredCurrency", true));
    }
}
