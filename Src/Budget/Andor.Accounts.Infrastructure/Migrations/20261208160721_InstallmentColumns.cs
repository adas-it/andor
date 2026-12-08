using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InstallmentColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_InstallmentGroupId",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "InstallmentGroupId" },
                filter: "[InstallmentGroupId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_InstallmentGroupId",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
