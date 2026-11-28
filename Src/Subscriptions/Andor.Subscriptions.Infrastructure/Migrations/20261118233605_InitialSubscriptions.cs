using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Andor.Subscriptions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialSubscriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "SubscriptionsOutbox");

            migrationBuilder.EnsureSchema(
                name: "Subscriptions");

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                schema: "SubscriptionsOutbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OccurredOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ProcessedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    Error = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    TargetQueue = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanCatalog",
                schema: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanCatalog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Subscription",
                schema: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Provider = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CurrentPeriodEnd = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelAtPeriodEnd = table.Column<bool>(type: "bit", nullable: false),
                    ProviderCustomerId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ProviderSubscriptionId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ProviderPriceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscription", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan",
                schema: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CatalogId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plan_PlanCatalog_CatalogId",
                        column: x => x.CatalogId,
                        principalSchema: "Subscriptions",
                        principalTable: "PlanCatalog",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlanChangeLogEntry",
                schema: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CatalogId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Summary = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanChangeLogEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanChangeLogEntry_PlanCatalog_CatalogId",
                        column: x => x.CatalogId,
                        principalSchema: "Subscriptions",
                        principalTable: "PlanCatalog",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlanEntitlement",
                schema: "Subscriptions",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: true),
                    LimitValue = table.Column<long>(type: "bigint", nullable: true),
                    IsUnlimited = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanEntitlement", x => new { x.PlanId, x.Key });
                    table.CheckConstraint("CK_PlanEntitlement_Kind", "([Kind] = 1 AND [Enabled] IS NOT NULL AND [LimitValue] IS NULL AND [IsUnlimited] = 0) OR ([Kind] = 2 AND [Enabled] IS NULL AND ([IsUnlimited] = 1 OR [LimitValue] IS NOT NULL) AND ([LimitValue] IS NULL OR [LimitValue] >= 0))");
                    table.ForeignKey(
                        name: "FK_PlanEntitlement_Plan_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "Subscriptions",
                        principalTable: "Plan",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlanPrice",
                schema: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    Interval = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ProviderPriceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ValidFrom = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ValidTo = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanPrice", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanPrice_Plan_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "Subscriptions",
                        principalTable: "Plan",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "Subscriptions",
                table: "PlanCatalog",
                columns: new[] { "Id", "UpdatedAt", "UpdatedBy", "Version" },
                values: new object[] { new Guid("5b8f0c2e-6a51-4c39-9a57-3f0b7d1e2a10"), new DateTime(2026, 11, 18, 0, 0, 0, 0, DateTimeKind.Utc), null, 1 });

            migrationBuilder.InsertData(
                schema: "Subscriptions",
                table: "Plan",
                columns: new[] { "Id", "CatalogId", "Code", "Currency", "IsActive", "IsDefault", "Name", "SortOrder" },
                values: new object[,]
                {
                    { new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), new Guid("5b8f0c2e-6a51-4c39-9a57-3f0b7d1e2a10"), "free", "EUR", true, true, "Free", 1 },
                    { new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), new Guid("5b8f0c2e-6a51-4c39-9a57-3f0b7d1e2a10"), "pro", "EUR", true, false, "Pro", 2 },
                    { new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), new Guid("5b8f0c2e-6a51-4c39-9a57-3f0b7d1e2a10"), "plus", "EUR", true, false, "Plus", 3 }
                });

            migrationBuilder.InsertData(
                schema: "Subscriptions",
                table: "PlanEntitlement",
                columns: new[] { "Key", "PlanId", "Enabled", "IsUnlimited", "Kind", "LimitValue" },
                values: new object[,]
                {
                    { "attachments.storage.mb", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 50L },
                    { "banking.auto_import", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), false, false, 1, null },
                    { "budgets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 3L },
                    { "categories.custom.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 5L },
                    { "history.months", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 3L },
                    { "members.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 1L },
                    { "reports.advanced", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), false, false, 1, null },
                    { "reports.export", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), false, false, 1, null },
                    { "support.priority", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), false, false, 1, null },
                    { "transactions.monthly.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, false, 2, 100L },
                    { "attachments.storage.mb", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 500L },
                    { "banking.auto_import", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), true, false, 1, null },
                    { "budgets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 10L },
                    { "categories.custom.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 20L },
                    { "history.months", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 12L },
                    { "members.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 3L },
                    { "reports.advanced", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), false, false, 1, null },
                    { "reports.export", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), true, false, 1, null },
                    { "support.priority", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), false, false, 1, null },
                    { "transactions.monthly.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, false, 2, 1000L },
                    { "attachments.storage.mb", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, false, 2, 5000L },
                    { "banking.auto_import", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), true, false, 1, null },
                    { "budgets.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, false, 2, 20L },
                    { "categories.custom.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, true, 2, 50L },
                    { "history.months", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, true, 2, 36L },
                    { "members.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, false, 2, 6L },
                    { "reports.advanced", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), true, false, 1, null },
                    { "reports.export", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), true, false, 1, null },
                    { "support.priority", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), true, false, 1, null },
                    { "transactions.monthly.max", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, true, 2, 5000L }
                });

            migrationBuilder.InsertData(
                schema: "Subscriptions",
                table: "PlanPrice",
                columns: new[] { "Id", "AmountMinor", "Currency", "Interval", "PlanId", "ProviderPriceId", "ValidFrom", "ValidTo" },
                values: new object[,]
                {
                    { new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a20000001"), 0L, "EUR", "month", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), null, new DateTime(2026, 11, 18, 0, 0, 0, 0, DateTimeKind.Utc), null },
                    { new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a20000002"), 499L, "EUR", "month", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), null, new DateTime(2026, 11, 18, 0, 0, 0, 0, DateTimeKind.Utc), null },
                    { new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a20000003"), 999L, "EUR", "month", new Guid("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), null, new DateTime(2026, 11, 18, 0, 0, 0, 0, DateTimeKind.Utc), null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_ProcessedOn_OccurredOn",
                schema: "SubscriptionsOutbox",
                table: "OutboxMessages",
                columns: new[] { "ProcessedOn", "OccurredOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan_CatalogId",
                schema: "Subscriptions",
                table: "Plan",
                column: "CatalogId");

            migrationBuilder.CreateIndex(
                name: "IX_Plan_Code",
                schema: "Subscriptions",
                table: "Plan",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanChangeLogEntry_CatalogId",
                schema: "Subscriptions",
                table: "PlanChangeLogEntry",
                column: "CatalogId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanChangeLogEntry_Version",
                schema: "Subscriptions",
                table: "PlanChangeLogEntry",
                column: "Version");

            migrationBuilder.CreateIndex(
                name: "IX_PlanPrice_PlanId_ValidTo",
                schema: "Subscriptions",
                table: "PlanPrice",
                columns: new[] { "PlanId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_ProviderSubscriptionId",
                schema: "Subscriptions",
                table: "Subscription",
                column: "ProviderSubscriptionId",
                unique: true,
                filter: "[ProviderSubscriptionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_UserId",
                schema: "Subscriptions",
                table: "Subscription",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutboxMessages",
                schema: "SubscriptionsOutbox");

            migrationBuilder.DropTable(
                name: "PlanChangeLogEntry",
                schema: "Subscriptions");

            migrationBuilder.DropTable(
                name: "PlanEntitlement",
                schema: "Subscriptions");

            migrationBuilder.DropTable(
                name: "PlanPrice",
                schema: "Subscriptions");

            migrationBuilder.DropTable(
                name: "Subscription",
                schema: "Subscriptions");

            migrationBuilder.DropTable(
                name: "Plan",
                schema: "Subscriptions");

            migrationBuilder.DropTable(
                name: "PlanCatalog",
                schema: "Subscriptions");
        }
    }
}
