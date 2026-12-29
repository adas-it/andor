using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Assets.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBrokerImports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "Quantity",
                schema: "Assets",
                table: "HoldingTrades",
                type: "decimal(28,10)",
                precision: 28,
                scale: 10,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,6)",
                oldPrecision: 18,
                oldScale: 6);

            migrationBuilder.AlterColumn<decimal>(
                name: "Price",
                schema: "Assets",
                table: "HoldingTrades",
                type: "decimal(28,10)",
                precision: 28,
                scale: 10,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,6)",
                oldPrecision: 18,
                oldScale: 6);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExecutedAt",
                schema: "Assets",
                table: "HoldingTrades",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Fees",
                schema: "Assets",
                table: "HoldingTrades",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "ImportId",
                schema: "Assets",
                table: "HoldingTrades",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImportKey",
                schema: "Assets",
                table: "HoldingTrades",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReportedResult",
                schema: "Assets",
                table: "HoldingTrades",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Isin",
                schema: "Assets",
                table: "Holdings",
                type: "nvarchar(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BrokerActivities",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrokerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ImportId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Ticker = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ImportKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrokerActivities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BrokerActivities_Assets_BrokerId",
                        column: x => x.BrokerId,
                        principalSchema: "Assets",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BrokerImports",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrokerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileNames = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    TradesCount = table.Column<int>(type: "int", nullable: false),
                    ActivitiesCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrokerImports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BrokerImports_Assets_BrokerId",
                        column: x => x.BrokerId,
                        principalSchema: "Assets",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HoldingTrades_AccountId_ImportId",
                schema: "Assets",
                table: "HoldingTrades",
                columns: new[] { "AccountId", "ImportId" });

            migrationBuilder.CreateIndex(
                name: "IX_HoldingTrades_HoldingId_ImportKey",
                schema: "Assets",
                table: "HoldingTrades",
                columns: new[] { "HoldingId", "ImportKey" },
                unique: true,
                filter: "[ImportKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BrokerActivities_AccountId_BrokerId_Date",
                schema: "Assets",
                table: "BrokerActivities",
                columns: new[] { "AccountId", "BrokerId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerActivities_BrokerId_ImportKey",
                schema: "Assets",
                table: "BrokerActivities",
                columns: new[] { "BrokerId", "ImportKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BrokerImports_AccountId_BrokerId",
                schema: "Assets",
                table: "BrokerImports",
                columns: new[] { "AccountId", "BrokerId" });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerImports_BrokerId",
                schema: "Assets",
                table: "BrokerImports",
                column: "BrokerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrokerActivities",
                schema: "Assets");

            migrationBuilder.DropTable(
                name: "BrokerImports",
                schema: "Assets");

            migrationBuilder.DropIndex(
                name: "IX_HoldingTrades_AccountId_ImportId",
                schema: "Assets",
                table: "HoldingTrades");

            migrationBuilder.DropIndex(
                name: "IX_HoldingTrades_HoldingId_ImportKey",
                schema: "Assets",
                table: "HoldingTrades");

            migrationBuilder.DropColumn(
                name: "ExecutedAt",
                schema: "Assets",
                table: "HoldingTrades");

            migrationBuilder.DropColumn(
                name: "Fees",
                schema: "Assets",
                table: "HoldingTrades");

            migrationBuilder.DropColumn(
                name: "ImportId",
                schema: "Assets",
                table: "HoldingTrades");

            migrationBuilder.DropColumn(
                name: "ImportKey",
                schema: "Assets",
                table: "HoldingTrades");

            migrationBuilder.DropColumn(
                name: "ReportedResult",
                schema: "Assets",
                table: "HoldingTrades");

            migrationBuilder.DropColumn(
                name: "Isin",
                schema: "Assets",
                table: "Holdings");

            migrationBuilder.AlterColumn<decimal>(
                name: "Quantity",
                schema: "Assets",
                table: "HoldingTrades",
                type: "decimal(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(28,10)",
                oldPrecision: 28,
                oldScale: 10);

            migrationBuilder.AlterColumn<decimal>(
                name: "Price",
                schema: "Assets",
                table: "HoldingTrades",
                type: "decimal(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(28,10)",
                oldPrecision: 28,
                oldScale: 10);
        }
    }
}
