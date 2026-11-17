using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ExternalIdentityProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExternalKey",
                table: "Users",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalProvider",
                table: "Users",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExternalGroupMappings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExternalGroup = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    AndorGroup = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalGroupMappings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExternalProviderStates",
                columns: table => new
                {
                    Provider = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalProviderStates", x => x.Provider);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_ExternalKey",
                table: "Users",
                column: "ExternalKey",
                unique: true,
                filter: "[ExternalKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalGroupMappings_Provider_ExternalGroup",
                table: "ExternalGroupMappings",
                columns: new[] { "Provider", "ExternalGroup" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExternalGroupMappings");

            migrationBuilder.DropTable(
                name: "ExternalProviderStates");

            migrationBuilder.DropIndex(
                name: "IX_Users_ExternalKey",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ExternalKey",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ExternalProvider",
                table: "Users");
        }
    }
}
