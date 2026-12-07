using Andor.Accounts.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Andor.Accounts.Infrastructure.Tests;

/// <summary>
/// Epic #278: the invite gets its creation and expiry dates and the hash of its link token. Existing invites are back-filled
/// (created when the history last recorded the invite; the open ones get 7 days from the migration) and Down drops it all.
/// </summary>
public class InviteTokenAndExpiryMigrationTests
{
    [Fact]
    public void Up_AddsTheDates_AndTheTokenHash()
    {
        var added = new InviteTokenAndExpiry().UpOperations.OfType<AddColumnOperation>().ToList();

        added.Should().OnlyContain(c => c.Table == "Invite" && c.Schema == "Accounts");
        added.Single(c => c.Name == "CreatedAt").IsNullable.Should().BeFalse();
        added.Single(c => c.Name == "ExpiresAt").IsNullable.Should().BeFalse();
        var hash = added.Single(c => c.Name == "TokenHash");
        hash.IsNullable.Should().BeTrue();
        hash.MaxLength.Should().Be(64);
        hash.IsUnicode.Should().BeFalse();
    }

    [Fact]
    public void Up_BackfillsBeforeIndexing_AndTheIndexIsUniqueOnIssuedTokens()
    {
        var up = new InviteTokenAndExpiry().UpOperations;

        var backfill = up.OfType<SqlOperation>().Single();
        backfill.Sql.Should().Be(InviteTokenAndExpiry.BackfillSql);
        backfill.Sql.Should().Contain("[Accounts].[AccountEvent]").And.Contain("DATEADD(day, 7");
        up.ToList().IndexOf(backfill).Should().BeGreaterThan(up.ToList().FindLastIndex(o => o is AddColumnOperation));

        var index = up.OfType<CreateIndexOperation>().Single();
        index.Name.Should().Be("IX_Invite_TokenHash");
        index.Columns.Should().Equal("TokenHash");
        index.IsUnique.Should().BeTrue();
        index.Filter.Should().Be("[TokenHash] IS NOT NULL");
    }

    [Fact]
    public void Down_DropsTheIndexAndTheColumns()
    {
        var down = new InviteTokenAndExpiry().DownOperations;

        down.OfType<DropIndexOperation>().Single().Name.Should().Be("IX_Invite_TokenHash");
        down.OfType<DropColumnOperation>().Select(o => o.Name).Should().BeEquivalentTo("CreatedAt", "ExpiresAt", "TokenHash");
    }
}
