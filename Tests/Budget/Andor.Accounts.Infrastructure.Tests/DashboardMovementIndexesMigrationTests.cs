using Andor.Accounts.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Andor.Accounts.Infrastructure.Tests;

/// <summary>
/// The indexes the dashboard reads seek on (Epic #265, F3.2): the migration rebuilds the movement indexes with the columns
/// those reads use included, adds the "recent" index, and its Down puts the previous indexes back.
/// </summary>
public class DashboardMovementIndexesMigrationTests
{
    private const string Include = "SqlServer:Include";

    private static readonly string[] Rebuilt =
    [
        "IX_FinancialMovement_AccountId_Date",
        "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth",
        "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth",
        "IX_FinancialMovementLine_FinancialMovementId",
    ];

    private static CreateIndexOperation Created(IEnumerable<MigrationOperation> operations, string name)
        => operations.OfType<CreateIndexOperation>().Single(o => o.Name == name);

    [Fact]
    public void Up_IncludesTheColumnsTheDashboardReads()
    {
        var up = new DashboardMovementIndexes().UpOperations;

        up.OfType<DropIndexOperation>().Select(o => o.Name).Should().BeEquivalentTo(Rebuilt);
        Created(up, "IX_FinancialMovement_AccountId_Date").Should().BeEquivalentTo(new
        {
            Table = "FinancialMovement", Schema = "Accounts", Columns = new[] { "AccountId", "Date" },
        });
        ((string[]?)Created(up, "IX_FinancialMovement_AccountId_Date")[Include]).Should().BeEquivalentTo(
            "Name", "Value", "Type", "Status", "PaymentMethodId", "SubCategoryId", "InvoiceYear", "InvoiceMonth", "IsDeleted");
        ((string[]?)Created(up, "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth")[Include]).Should().BeEquivalentTo(
            "Date", "Name", "Value", "Type", "Status", "SubCategoryId", "IsDeleted");
        ((string[]?)Created(up, "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth")[Include]).Should().BeEquivalentTo(
            "Status", "PaymentMethodId", "IsDeleted");
        ((string[]?)Created(up, "IX_FinancialMovementLine_FinancialMovementId")[Include]).Should().BeEquivalentTo("SubCategoryId", "Value");
    }

    [Fact]
    public void Up_AddsTheRecentIndex_NewestFirst_WithoutTheDeletedMovements()
    {
        var recent = Created(new DashboardMovementIndexes().UpOperations, "IX_FinancialMovement_AccountId_CreatedAt");

        recent.Columns.Should().Equal("AccountId", "CreatedAt");
        recent.IsDescending.Should().Equal(false, true);
        recent.Filter.Should().Be("[IsDeleted] = CAST(0 AS bit)");
    }

    [Fact]
    public void Down_RestoresTheIndexesWithoutIncludedColumns_AndDropsTheRecentOne()
    {
        var down = new DashboardMovementIndexes().DownOperations;

        down.OfType<DropIndexOperation>().Select(o => o.Name).Should().BeEquivalentTo(Rebuilt.Append("IX_FinancialMovement_AccountId_CreatedAt"));
        down.OfType<CreateIndexOperation>().Select(o => o.Name).Should().BeEquivalentTo(Rebuilt);
        down.OfType<CreateIndexOperation>().Should().OnlyContain(o => o.FindAnnotation(Include) == null);
    }
}
