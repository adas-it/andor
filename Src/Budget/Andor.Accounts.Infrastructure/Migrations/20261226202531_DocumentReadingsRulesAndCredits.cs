using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DocumentReadingsRulesAndCredits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ReadingId",
                schema: "Accounts",
                table: "AssistantSession",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CacheReadTokens",
                schema: "Accounts",
                table: "AiUsage",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "CacheWriteTokens",
                schema: "Accounts",
                table: "AiUsage",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "Credits",
                schema: "Accounts",
                table: "AiUsage",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "Version",
                schema: "Accounts",
                table: "AiUsage",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "ProposalJson",
                schema: "Accounts",
                table: "AiDraft",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DocumentReading",
                schema: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(847)", maxLength: 847, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ReadingJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProposalJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentReading", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DocumentRule",
                schema: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Supplier = table.Column<string>(type: "nvarchar(527)", maxLength: 527, nullable: false),
                    SupplierTaxId = table.Column<string>(type: "nvarchar(167)", maxLength: 167, nullable: false),
                    DocumentType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1247)", maxLength: 1247, nullable: false),
                    ParamsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentRule", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentReading_AccountId_UserId_FileHash",
                schema: "Accounts",
                table: "DocumentReading",
                columns: new[] { "AccountId", "UserId", "FileHash" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentReading_ExpiresAt",
                schema: "Accounts",
                table: "DocumentReading",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentRule_AccountId",
                schema: "Accounts",
                table: "DocumentRule",
                column: "AccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentReading",
                schema: "Accounts");

            migrationBuilder.DropTable(
                name: "DocumentRule",
                schema: "Accounts");

            migrationBuilder.DropColumn(
                name: "ReadingId",
                schema: "Accounts",
                table: "AssistantSession");

            migrationBuilder.DropColumn(
                name: "CacheReadTokens",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.DropColumn(
                name: "CacheWriteTokens",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.DropColumn(
                name: "Credits",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.DropColumn(
                name: "Version",
                schema: "Accounts",
                table: "AiUsage");

            migrationBuilder.DropColumn(
                name: "ProposalJson",
                schema: "Accounts",
                table: "AiDraft");
        }
    }
}
