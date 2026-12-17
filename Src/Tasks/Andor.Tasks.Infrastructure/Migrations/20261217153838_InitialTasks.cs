using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Tasks.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlanningTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DoneAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpectedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ExpectedSubCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpectedPaymentMethodId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpectedMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanningTasks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanningTasks_AccountId_AssetId",
                table: "PlanningTasks",
                columns: new[] { "AccountId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanningTasks_AccountId_DoneAt_DueDate",
                table: "PlanningTasks",
                columns: new[] { "AccountId", "DoneAt", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanningTasks_AccountId_GoalId",
                table: "PlanningTasks",
                columns: new[] { "AccountId", "GoalId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanningTasks");
        }
    }
}
