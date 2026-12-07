using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CardCashAdvanceTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ParentMovementId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TransferKind",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Transfers",
                schema: "Accounts",
                table: "CashFlow",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_ParentMovementId",
                schema: "Accounts",
                table: "FinancialMovement",
                column: "ParentMovementId");

            migrationBuilder.AddForeignKey(
                name: "FK_FinancialMovement_FinancialMovement_ParentMovementId",
                schema: "Accounts",
                table: "FinancialMovement",
                column: "ParentMovementId",
                principalSchema: "Accounts",
                principalTable: "FinancialMovement",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancialMovement_FinancialMovement_ParentMovementId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_ParentMovementId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "ParentMovementId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "TransferKind",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "Transfers",
                schema: "Accounts",
                table: "CashFlow");
        }
    }
}
