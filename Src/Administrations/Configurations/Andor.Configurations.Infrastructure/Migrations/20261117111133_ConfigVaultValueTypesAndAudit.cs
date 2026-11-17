using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Configurations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConfigVaultValueTypesAndAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                schema: "Administration",
                table: "Configuration",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "Administration",
                table: "Configuration",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<bool>(
                name: "Hide",
                schema: "Administration",
                table: "Configuration",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                schema: "Administration",
                table: "Configuration",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "Administration",
                table: "Configuration",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<int>(
                name: "ValueType",
                schema: "Administration",
                table: "Configuration",
                type: "int",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.CreateIndex(
                name: "IX_Configuration_Name_StartDate",
                schema: "Administration",
                table: "Configuration",
                columns: new[] { "Name", "StartDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Configuration_Name_StartDate",
                schema: "Administration",
                table: "Configuration");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                schema: "Administration",
                table: "Configuration");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                schema: "Administration",
                table: "Configuration");

            migrationBuilder.DropColumn(
                name: "Hide",
                schema: "Administration",
                table: "Configuration");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                schema: "Administration",
                table: "Configuration");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "Administration",
                table: "Configuration");

            migrationBuilder.DropColumn(
                name: "ValueType",
                schema: "Administration",
                table: "Configuration");
        }
    }
}
