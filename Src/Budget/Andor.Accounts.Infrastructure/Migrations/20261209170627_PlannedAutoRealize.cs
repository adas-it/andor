using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlannedAutoRealize : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoRealize",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AutoRealize",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AutoRealize_Date",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AutoRealize", "Date" });

            // Planned movements (and recurrences) already paid by automatic debit (kind 6) realize themselves, as new ones do.
            migrationBuilder.Sql(@"
UPDATE fm SET fm.[AutoRealize] = 1
FROM [Accounts].[FinancialMovement] fm
JOIN [Accounts].[PaymentMethod] pm ON pm.[Id] = fm.[PaymentMethodId]
WHERE pm.[Kind] = 6 AND fm.[Status] = 2 AND fm.[IsDeleted] = 0;
UPDATE r SET r.[AutoRealize] = 1
FROM [Accounts].[RecurringMovement] r
JOIN [Accounts].[PaymentMethod] pm ON pm.[Id] = r.[PaymentMethodId]
WHERE pm.[Kind] = 6 AND r.[IsActive] = 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AutoRealize_Date",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "AutoRealize",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "AutoRealize",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
