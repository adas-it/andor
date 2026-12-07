using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EditorEditsClassifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // an administrator may already have granted them in the Admin portal
            foreach (var permission in new[] { "categories.edit", "payment_methods.edit" })
            {
                migrationBuilder.Sql($"""
                    IF NOT EXISTS (SELECT 1 FROM [Accounts].[AccountRolePermission]
                                   WHERE [Permission] = '{permission}' AND [Role] = 'editor')
                        INSERT INTO [Accounts].[AccountRolePermission] ([Permission], [Role]) VALUES ('{permission}', 'editor');
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "Accounts",
                table: "AccountRolePermission",
                keyColumns: new[] { "Permission", "Role" },
                keyValues: new object[] { "categories.edit", "editor" });

            migrationBuilder.DeleteData(
                schema: "Accounts",
                table: "AccountRolePermission",
                keyColumns: new[] { "Permission", "Role" },
                keyValues: new object[] { "payment_methods.edit", "editor" });
        }
    }
}
