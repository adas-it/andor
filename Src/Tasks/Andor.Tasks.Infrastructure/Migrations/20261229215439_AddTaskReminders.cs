using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Tasks.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RemindAtUtc",
                table: "PlanningTasks",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReminderDaysBefore",
                table: "PlanningTasks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReminderText",
                table: "PlanningTasks",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ReminderTime",
                table: "PlanningTasks",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReminderTimeZone",
                table: "PlanningTasks",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReminderUserId",
                table: "PlanningTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanningTasks_RemindAtUtc",
                table: "PlanningTasks",
                column: "RemindAtUtc",
                filter: "[RemindAtUtc] IS NOT NULL AND [DoneAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PlanningTasks_RemindAtUtc",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "RemindAtUtc",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "ReminderDaysBefore",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "ReminderText",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "ReminderTime",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "ReminderTimeZone",
                table: "PlanningTasks");

            migrationBuilder.DropColumn(
                name: "ReminderUserId",
                table: "PlanningTasks");
        }
    }
}
