using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Assets.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTaxSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TaxCode",
                schema: "Assets",
                table: "Holdings",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxCountry",
                schema: "Assets",
                table: "Holdings",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TaxListed",
                schema: "Assets",
                table: "Holdings",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ForeignTax",
                schema: "Assets",
                table: "BrokerActivities",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "GrossAmount",
                schema: "Assets",
                table: "BrokerActivities",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Isin",
                schema: "Assets",
                table: "BrokerActivities",
                type: "nvarchar(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayerTaxId",
                schema: "Assets",
                table: "BrokerActivities",
                type: "nvarchar(9)",
                maxLength: 9,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PortugueseTax",
                schema: "Assets",
                table: "BrokerActivities",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxCode",
                schema: "Assets",
                table: "BrokerActivities",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxCountry",
                schema: "Assets",
                table: "BrokerActivities",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxNote",
                schema: "Assets",
                table: "BrokerActivities",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BrokerCountry",
                schema: "Assets",
                table: "Assets",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Securities",
                schema: "Assets",
                columns: table => new
                {
                    Isin = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    Ticker = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    Country = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: true),
                    TaxCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Securities", x => x.Isin);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Securities_Ticker",
                schema: "Assets",
                table: "Securities",
                column: "Ticker");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Securities",
                schema: "Assets");

            migrationBuilder.DropColumn(
                name: "TaxCode",
                schema: "Assets",
                table: "Holdings");

            migrationBuilder.DropColumn(
                name: "TaxCountry",
                schema: "Assets",
                table: "Holdings");

            migrationBuilder.DropColumn(
                name: "TaxListed",
                schema: "Assets",
                table: "Holdings");

            migrationBuilder.DropColumn(
                name: "ForeignTax",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "GrossAmount",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "Isin",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "PayerTaxId",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "PortugueseTax",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "TaxCode",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "TaxCountry",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "TaxNote",
                schema: "Assets",
                table: "BrokerActivities");

            migrationBuilder.DropColumn(
                name: "BrokerCountry",
                schema: "Assets",
                table: "Assets");
        }
    }
}
