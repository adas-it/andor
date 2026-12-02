using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ChatPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "Accounts",
                table: "AccountRolePermission",
                columns: new[] { "Permission", "Role" },
                values: new object[,]
                {
                    { "chat.view", "editor" },
                    { "chat.write", "editor" },
                    { "chat.view", "viewer" },
                    { "chat.write", "viewer" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "Accounts",
                table: "AccountRolePermission",
                keyColumns: new[] { "Permission", "Role" },
                keyValues: new object[] { "chat.view", "editor" });

            migrationBuilder.DeleteData(
                schema: "Accounts",
                table: "AccountRolePermission",
                keyColumns: new[] { "Permission", "Role" },
                keyValues: new object[] { "chat.write", "editor" });

            migrationBuilder.DeleteData(
                schema: "Accounts",
                table: "AccountRolePermission",
                keyColumns: new[] { "Permission", "Role" },
                keyValues: new object[] { "chat.view", "viewer" });

            migrationBuilder.DeleteData(
                schema: "Accounts",
                table: "AccountRolePermission",
                keyColumns: new[] { "Permission", "Role" },
                keyValues: new object[] { "chat.write", "viewer" });
        }
    }
}
