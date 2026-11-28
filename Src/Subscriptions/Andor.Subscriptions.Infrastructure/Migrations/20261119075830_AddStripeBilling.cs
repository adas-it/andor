using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Subscriptions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStripeBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BillingCustomer",
                schema: "Subscriptions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CustomerId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingCustomer", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "ProcessedProviderEvent",
                schema: "Subscriptions",
                columns: table => new
                {
                    EventId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessedProviderEvent", x => x.EventId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanPrice_ProviderPriceId",
                schema: "Subscriptions",
                table: "PlanPrice",
                column: "ProviderPriceId",
                unique: true,
                filter: "[ProviderPriceId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BillingCustomer_CustomerId",
                schema: "Subscriptions",
                table: "BillingCustomer",
                column: "CustomerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessedProviderEvent_ProcessedAt",
                schema: "Subscriptions",
                table: "ProcessedProviderEvent",
                column: "ProcessedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BillingCustomer",
                schema: "Subscriptions");

            migrationBuilder.DropTable(
                name: "ProcessedProviderEvent",
                schema: "Subscriptions");

            migrationBuilder.DropIndex(
                name: "IX_PlanPrice_ProviderPriceId",
                schema: "Subscriptions",
                table: "PlanPrice");
        }
    }
}
