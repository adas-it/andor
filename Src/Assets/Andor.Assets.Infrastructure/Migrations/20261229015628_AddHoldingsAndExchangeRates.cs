using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Assets.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHoldingsAndExchangeRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExchangeRates",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    UnitsPerAccountUnit = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Holdings",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrokerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Ticker = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ClassKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    PriceDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Holdings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Holdings_Assets_BrokerId",
                        column: x => x.BrokerId,
                        principalSchema: "Assets",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HoldingTrades",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HoldingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HoldingTrades", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HoldingTrades_Holdings_HoldingId",
                        column: x => x.HoldingId,
                        principalSchema: "Assets",
                        principalTable: "Holdings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRates_AccountId_Currency",
                schema: "Assets",
                table: "ExchangeRates",
                columns: new[] { "AccountId", "Currency" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Holdings_AccountId_BrokerId",
                schema: "Assets",
                table: "Holdings",
                columns: new[] { "AccountId", "BrokerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Holdings_AccountId_PartId",
                schema: "Assets",
                table: "Holdings",
                columns: new[] { "AccountId", "PartId" });

            migrationBuilder.CreateIndex(
                name: "IX_Holdings_BrokerId",
                schema: "Assets",
                table: "Holdings",
                column: "BrokerId");

            migrationBuilder.CreateIndex(
                name: "IX_HoldingTrades_HoldingId_Date",
                schema: "Assets",
                table: "HoldingTrades",
                columns: new[] { "HoldingId", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExchangeRates",
                schema: "Assets");

            migrationBuilder.DropTable(
                name: "HoldingTrades",
                schema: "Assets");

            migrationBuilder.DropTable(
                name: "Holdings",
                schema: "Assets");
        }
    }
}
