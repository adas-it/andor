using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlanningLinksAndMovementRefs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AssetId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GoalId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CategoryLink",
                schema: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlannedMonthlyAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CategoryLink", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_AssetId",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "AssetId" },
                filter: "[AssetId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_GoalId",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "GoalId" },
                filter: "[GoalId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CategoryLink_AccountId_AssetId",
                schema: "Accounts",
                table: "CategoryLink",
                columns: new[] { "AccountId", "AssetId" },
                filter: "[AssetId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CategoryLink_AccountId_GoalId",
                schema: "Accounts",
                table: "CategoryLink",
                columns: new[] { "AccountId", "GoalId" },
                filter: "[GoalId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CategoryLink_AccountId_SubCategoryId",
                schema: "Accounts",
                table: "CategoryLink",
                columns: new[] { "AccountId", "SubCategoryId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CategoryLink",
                schema: "Accounts");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_AssetId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_GoalId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "AssetId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "GoalId",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
