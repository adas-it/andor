using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MovementDiscount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DiscountExpectedAt",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiscountKind",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountValue",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiscountExpectedAt",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "DiscountKind",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "DiscountValue",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
