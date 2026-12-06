using Andor.Accounts.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Andor.Accounts.Infrastructure.Tests;

/// <summary>
/// Spec transferencias: the migration adds the transfer kind and the parent (fee → card cash advance) to the movement, the
/// transfers column to the cash flow, and its Down takes all of it away.
/// </summary>
public class CardCashAdvanceTransfersMigrationTests
{
    [Fact]
    public void Up_AddsTheColumns_AndTheSelfReferenceOfTheFee()
    {
        var up = new CardCashAdvanceTransfers().UpOperations;

        up.OfType<AddColumnOperation>().Select(o => (o.Table, o.Name, o.IsNullable)).Should().BeEquivalentTo(
        [
            ("FinancialMovement", "ParentMovementId", true),
            ("FinancialMovement", "TransferKind", true),
            ("CashFlow", "Transfers", false),
        ]);
        up.OfType<AddColumnOperation>().Single(o => o.Name == "Transfers").DefaultValue.Should().Be(0m);
        up.OfType<CreateIndexOperation>().Should().ContainSingle().Which.Columns.Should().Equal("ParentMovementId");
        var key = up.OfType<AddForeignKeyOperation>().Should().ContainSingle().Subject;
        key.PrincipalTable.Should().Be("FinancialMovement");
        key.OnDelete.Should().Be(ReferentialAction.Restrict, "deleting an advance soft-deletes its fee; nothing cascades in the database");
    }

    [Fact]
    public void Down_DropsTheKeyTheIndexAndTheColumns()
    {
        var down = new CardCashAdvanceTransfers().DownOperations;

        down.OfType<DropForeignKeyOperation>().Should().ContainSingle();
        down.OfType<DropIndexOperation>().Should().ContainSingle().Which.Name.Should().Be("IX_FinancialMovement_ParentMovementId");
        down.OfType<DropColumnOperation>().Select(o => o.Name).Should().BeEquivalentTo("ParentMovementId", "TransferKind", "Transfers");
    }
}
