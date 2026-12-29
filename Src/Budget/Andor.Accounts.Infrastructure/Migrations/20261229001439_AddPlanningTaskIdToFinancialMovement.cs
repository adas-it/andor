using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanningTaskIdToFinancialMovement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PlanningTaskId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_PlanningTaskId",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "PlanningTaskId" },
                filter: "[PlanningTaskId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_PlanningTaskId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "PlanningTaskId",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
