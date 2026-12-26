using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BudgetAreaDeductions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDeduction",
                schema: "Accounts",
                table: "BudgetArea",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Without the column the row of the deductions would read as one more area (its links go by cascade).
            migrationBuilder.Sql("DELETE FROM [Accounts].[BudgetArea] WHERE [IsDeduction] = 1;");

            migrationBuilder.DropColumn(
                name: "IsDeduction",
                schema: "Accounts",
                table: "BudgetArea");
        }
    }
}
