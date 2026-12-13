using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ClassificationPeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ValidFrom",
                schema: "Accounts",
                table: "AccountSubCategory",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ValidTo",
                schema: "Accounts",
                table: "AccountSubCategory",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ValidFrom",
                schema: "Accounts",
                table: "AccountPaymentMethod",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ValidTo",
                schema: "Accounts",
                table: "AccountPaymentMethod",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ValidFrom",
                schema: "Accounts",
                table: "AccountCategory",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ValidTo",
                schema: "Accounts",
                table: "AccountCategory",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ValidFrom",
                schema: "Accounts",
                table: "AccountSubCategory");

            migrationBuilder.DropColumn(
                name: "ValidTo",
                schema: "Accounts",
                table: "AccountSubCategory");

            migrationBuilder.DropColumn(
                name: "ValidFrom",
                schema: "Accounts",
                table: "AccountPaymentMethod");

            migrationBuilder.DropColumn(
                name: "ValidTo",
                schema: "Accounts",
                table: "AccountPaymentMethod");

            migrationBuilder.DropColumn(
                name: "ValidFrom",
                schema: "Accounts",
                table: "AccountCategory");

            migrationBuilder.DropColumn(
                name: "ValidTo",
                schema: "Accounts",
                table: "AccountCategory");
        }
    }
}
