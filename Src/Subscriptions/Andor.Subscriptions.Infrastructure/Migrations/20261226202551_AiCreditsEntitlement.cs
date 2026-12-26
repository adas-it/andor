using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Andor.Subscriptions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiCreditsEntitlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                columns: new[] { "Key", "PlanId", "Enabled", "IsUnlimited", "Kind", "LimitValue" },
                values: new object[,]
                {
                    { "ai.credits.monthly", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, true, 2, null },
                    { "ai.credits.monthly", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, true, 2, null },
                    { "ai.credits.monthly", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, true, 2, null }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "ai.credits.monthly", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "ai.credits.monthly", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "ai.credits.monthly", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003") });
        }
    }
}
