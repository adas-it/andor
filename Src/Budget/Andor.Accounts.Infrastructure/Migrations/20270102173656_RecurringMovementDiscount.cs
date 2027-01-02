using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RecurringMovementDiscount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CashbackOnInvoice",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "DiscountKind",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiscountOffsetDays",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountValue",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CashbackOnInvoice",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "DiscountKind",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "DiscountOffsetDays",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "DiscountValue",
                schema: "Accounts",
                table: "RecurringMovement");
        }
    }
}
