using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.ConfigVault.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SecretExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                schema: "ConfigVault",
                table: "Secrets",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                schema: "ConfigVault",
                table: "Secrets");
        }
    }
}
