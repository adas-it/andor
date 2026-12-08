using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PayslipGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PayslipId",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayslipId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_PayslipId",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "PayslipId" },
                filter: "[PayslipId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_PayslipId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "PayslipId",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "PayslipId",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
