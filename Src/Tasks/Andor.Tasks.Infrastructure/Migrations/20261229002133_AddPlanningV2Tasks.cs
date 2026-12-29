using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Tasks.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanningV2Tasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "AnchorDay",
                table: "PlanningTasks",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LinkedExistingMovement",
                table: "PlanningTasks",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "PaidAmount",
                table: "PlanningTasks",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaidByUserId",
                table: "PlanningTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PaidFromReserve",
                table: "PlanningTasks",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PaidOn",
                table: "PlanningTasks",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PreviousTaskId",
                table: "PlanningTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Quantity",
                table: "PlanningTasks",
                type: "decimal(9,2)",
                precision: 9,
                scale: 2,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<int>(
                name: "Repeat",
                table: "PlanningTasks",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RepeatUntil",
                table: "PlanningTasks",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ResponsibleUserId",
                table: "PlanningTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "PlanningTasks",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitAmount",
                table: "PlanningTasks",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PlanReservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectType = table.Column<int>(type: "int", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanReservations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    TemplateKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Color = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    TasksJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanTemplates", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanningTasks_AccountId_ExpectedMovementId",
                table: "PlanningTasks",
                columns: new[] { "AccountId", "ExpectedMovementId" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanningTasks_AccountId_PreviousTaskId",
                table: "PlanningTasks",
                columns: new[] { "AccountId", "PreviousTaskId" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanReservations_AccountId_SubjectType_SubjectId",
                table: "PlanReservations",
                columns: new[] { "AccountId", "SubjectType", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanTemplates_AccountId_Kind",
                table: "PlanTemplates",
                columns: new[] { "AccountId", "Kind" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanReservations");

            migrationBuilder.DropTable(
                name: "PlanTemplates");

            migrationBuilder.DropIndex(
                name: "IX_PlanningTasks_AccountId_ExpectedMovementId",
                table: "PlanningTasks");

            migrationBuilder.DropIndex(
                name: "IX_PlanningTasks_AccountId_PreviousTaskId",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "AnchorDay",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "LinkedExistingMovement",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "PaidAmount",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "PaidByUserId",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "PaidFromReserve",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "PaidOn",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "PreviousTaskId",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "Quantity",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "Repeat",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "RepeatUntil",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "ResponsibleUserId",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "UnitAmount",
                table: "PlanningTasks");
        }
    }
}
