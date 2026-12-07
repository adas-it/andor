using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MovementEventAccountIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementEvent_AccountId_Action_OccurredAt",
                schema: "Accounts",
                table: "FinancialMovementEvent",
                columns: new[] { "AccountId", "Action", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovementEvent_AccountId_Action_OccurredAt",
                schema: "Accounts",
                table: "FinancialMovementEvent");
        }
    }
}
