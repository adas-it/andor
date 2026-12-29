using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RecurrenceRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "EndDate",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxCount",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RepeatEvery",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<byte>(
                name: "RepeatMonthBy",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<byte>(
                name: "RepeatUnit",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddColumn<byte>(
                name: "RepeatWeekOrdinal",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "RepeatWeekdays",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RecurrenceDate",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_RecurrenceId_RecurrenceDate",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "RecurrenceId", "RecurrenceDate" },
                filter: "[RecurrenceId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_RecurrenceId_RecurrenceDate",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "EndDate",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "MaxCount",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "RepeatEvery",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "RepeatMonthBy",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "RepeatUnit",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "RepeatWeekOrdinal",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "RepeatWeekdays",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "StartDate",
                schema: "Accounts",
                table: "RecurringMovement");

            migrationBuilder.DropColumn(
                name: "RecurrenceDate",
                schema: "Accounts",
                table: "FinancialMovement");
        }
    }
}
