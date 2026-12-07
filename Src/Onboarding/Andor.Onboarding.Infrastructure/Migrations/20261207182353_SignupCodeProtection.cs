using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Onboarding.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SignupCodeProtection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CodeExpiresAt",
                schema: "Onboarding",
                table: "SignupRequest",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CodeWindowStartedAt",
                schema: "Onboarding",
                table: "SignupRequest",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CodesInWindow",
                schema: "Onboarding",
                table: "SignupRequest",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "FailedAttempts",
                schema: "Onboarding",
                table: "SignupRequest",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CodeExpiresAt",
                schema: "Onboarding",
                table: "SignupRequest");

            migrationBuilder.DropColumn(
                name: "CodeWindowStartedAt",
                schema: "Onboarding",
                table: "SignupRequest");

            migrationBuilder.DropColumn(
                name: "CodesInWindow",
                schema: "Onboarding",
                table: "SignupRequest");

            migrationBuilder.DropColumn(
                name: "FailedAttempts",
                schema: "Onboarding",
                table: "SignupRequest");
        }
    }
}
