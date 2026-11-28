using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlansAndEntitlements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BillingOwnerUserId",
                schema: "Accounts",
                table: "Account",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Existing budgets: the billing owner is the first Owner (PermissionType key 3), i.e. the creator (ADR-0010).
            migrationBuilder.Sql("""
                UPDATE a
                SET a.BillingOwnerUserId = o.UserId
                FROM [Accounts].[Account] a
                CROSS APPLY (
                    SELECT TOP (1) m.UserId
                    FROM [Accounts].[AccountUser] m
                    WHERE m.AccountId = a.Id AND m.PermissionType = 3
                    ORDER BY m.[Order]
                ) o;
                """);

            migrationBuilder.CreateTable(
                name: "AccountRolePermission",
                schema: "Accounts",
                columns: table => new
                {
                    Role = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Permission = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountRolePermission", x => new { x.Role, x.Permission });
                });

            migrationBuilder.CreateTable(
                name: "BillingOwnerSubscription",
                schema: "Accounts",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CurrentPeriodEnd = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EventDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingOwnerSubscription", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "PlanEntitlementsSnapshot",
                schema: "Accounts",
                columns: table => new
                {
                    PlanCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    CatalogVersion = table.Column<int>(type: "int", nullable: false),
                    FeaturesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    LimitsJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanEntitlementsSnapshot", x => x.PlanCode);
                });

            migrationBuilder.InsertData(
                schema: "Accounts",
                table: "AccountRolePermission",
                columns: new[] { "Permission", "Role" },
                values: new object[,]
                {
                    { "budgets.edit", "editor" },
                    { "budgets.view", "editor" },
                    { "categories.create", "editor" },
                    { "categories.view", "editor" },
                    { "members.view", "editor" },
                    { "payment_methods.create", "editor" },
                    { "payment_methods.view", "editor" },
                    { "reports.view", "editor" },
                    { "transactions.create", "editor" },
                    { "transactions.delete", "editor" },
                    { "transactions.edit", "editor" },
                    { "transactions.view", "editor" },
                    { "budgets.view", "viewer" },
                    { "categories.view", "viewer" },
                    { "members.view", "viewer" },
                    { "payment_methods.view", "viewer" },
                    { "reports.view", "viewer" },
                    { "transactions.view", "viewer" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Account_BillingOwnerUserId",
                schema: "Accounts",
                table: "Account",
                column: "BillingOwnerUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountRolePermission",
                schema: "Accounts");

            migrationBuilder.DropTable(
                name: "BillingOwnerSubscription",
                schema: "Accounts");

            migrationBuilder.DropTable(
                name: "PlanEntitlementsSnapshot",
                schema: "Accounts");

            migrationBuilder.DropIndex(
                name: "IX_Account_BillingOwnerUserId",
                schema: "Accounts",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "BillingOwnerUserId",
                schema: "Accounts",
                table: "Account");
        }
    }
}
