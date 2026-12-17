using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Andor.Subscriptions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlanningEntitlements : Migration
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
                    { "assets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 3L },
                    { "goals.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 2L },
                    { "tasks.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 10L },
                    { "assets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 15L },
                    { "goals.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 10L },
                    { "tasks.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 50L },
                    { "assets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, true, 2, null },
                    { "goals.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, true, 2, null },
                    { "tasks.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, true, 2, null }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "assets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "goals.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "tasks.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "assets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "goals.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "tasks.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "assets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "goals.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003") });

            migrationBuilder.DeleteData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                keyColumns: new[] { "Key", "PlanId" },
                keyValues: new object[] { "tasks.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003") });
        }
    }
}
