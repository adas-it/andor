using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.ConfigVault.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SentExpiryAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SentAlerts",
                schema: "ConfigVault",
                columns: table => new
                {
                    Key = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SentAlerts", x => x.Key);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SentAlerts",
                schema: "ConfigVault");
        }
    }
}
