using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Assets.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanningV2Assets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Color",
                schema: "Assets",
                table: "Assets",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CoverBlobName",
                schema: "Assets",
                table: "Assets",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "CoverScene",
                schema: "Assets",
                table: "Assets",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                schema: "Assets",
                table: "Assets",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetailsJson",
                schema: "Assets",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsFavorite",
                schema: "Assets",
                table: "Assets",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte>(
                name: "Priority",
                schema: "Assets",
                table: "Assets",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)3);

            migrationBuilder.AddColumn<Guid>(
                name: "ResponsibleUserId",
                schema: "Assets",
                table: "Assets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "Assets",
                table: "Assets",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<string>(
                name: "TemplateKey",
                schema: "Assets",
                table: "Assets",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AssetNotes",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssetNotes_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "Assets",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssetNotes_AccountId_AssetId_Date",
                schema: "Assets",
                table: "AssetNotes",
                columns: new[] { "AccountId", "AssetId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_AssetNotes_AssetId",
                schema: "Assets",
                table: "AssetNotes",
                column: "AssetId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssetNotes",
                schema: "Assets");

            migrationBuilder.DropColumn(
                name: "Color",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "CoverBlobName",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "CoverScene",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Currency",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "DetailsJson",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "IsFavorite",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Priority",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ResponsibleUserId",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "Assets",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "TemplateKey",
                schema: "Assets",
                table: "Assets");
        }
    }
}
