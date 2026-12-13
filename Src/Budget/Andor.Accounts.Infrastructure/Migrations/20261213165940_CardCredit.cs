using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CardCredit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CardCreditKind",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CashbackOnInvoice",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OffsetsExpense",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "OriginalPurchaseId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CardCreditKind",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "CashbackOnInvoice",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "OffsetsExpense",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "OriginalPurchaseId",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
