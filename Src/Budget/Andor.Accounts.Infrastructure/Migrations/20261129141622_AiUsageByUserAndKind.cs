using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiUsageByUserAndKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AiUsage_AccountId_Month_Model",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                schema: "Accounts",
                table: "AiUsage",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "document_read");

            migrationBuilder.AddColumn<Guid>(
                name: "UserId",
                schema: "Accounts",
                table: "AiUsage",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiUsage_AccountId_Month_Model_UserId_Kind",
                schema: "Accounts",
                table: "AiUsage",
                columns: new[] { "AccountId", "Month", "Model", "UserId", "Kind" },
                unique: true,
                filter: "[UserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AiUsage_AccountId_Month_Model_UserId_Kind",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.DropColumn(
                name: "Kind",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.DropColumn(
                name: "UserId",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.CreateIndex(
                name: "IX_AiUsage_AccountId_Month_Model",
                schema: "Accounts",
                table: "AiUsage",
                columns: new[] { "AccountId", "Month", "Model" },
                unique: true);
        }
    }
}
