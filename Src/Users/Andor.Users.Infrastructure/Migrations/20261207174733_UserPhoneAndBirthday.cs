using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Users.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UserPhoneAndBirthday : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "Birthday",
                schema: "Users",
                table: "User",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                schema: "Users",
                table: "User",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Birthday",
                schema: "Users",
                table: "User");

            migrationBuilder.DropColumn(
                name: "Phone",
                schema: "Users",
                table: "User");
        }
    }
}
