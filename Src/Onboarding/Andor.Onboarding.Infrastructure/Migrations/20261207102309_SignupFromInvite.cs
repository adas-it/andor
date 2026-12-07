using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Onboarding.Infrastructure.Migrations
{
    /// <summary>
    /// Epic #278: a sign-up records where it came from ("self" or "invite") and, for an invite link, the invite id.
    /// </summary>
    public partial class SignupFromInvite : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InviteId",
                schema: "Onboarding",
                table: "SignupRequest",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Origin",
                schema: "Onboarding",
                table: "SignupRequest",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: false,
                // Every existing sign-up was started on the landing page.
                defaultValue: "self");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InviteId",
                schema: "Onboarding",
                table: "SignupRequest");

            migrationBuilder.DropColumn(
                name: "Origin",
                schema: "Onboarding",
                table: "SignupRequest");
        }
    }
}
