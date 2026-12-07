using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PasswordResetTicket : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PasswordResetTicketExpiresAt",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PasswordResetTicketHash",
                table: "Users",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PasswordResetTicketExpiresAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PasswordResetTicketHash",
                table: "Users");
        }
    }
}
