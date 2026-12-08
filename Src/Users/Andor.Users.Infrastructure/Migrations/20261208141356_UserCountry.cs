using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Users.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UserCountry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Country",
                schema: "Users",
                table: "User",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: true);

            // Existing users are test data: taken from the profile currency when one was chosen; the others are
            // asked in the profile (account currencies live in another module's database).
            migrationBuilder.Sql(@"
                UPDATE [Users].[User] SET [Country] = CASE [PreferredCurrencyId]
                    WHEN '81f2562e-c81f-4ab8-8a78-184cba8269f9' THEN 'PT'
                    WHEN '23c4a34f-53c5-44e3-aca6-a6733358e906' THEN 'BR'
                END
                WHERE [PreferredCurrencyId] IN
                    ('81f2562e-c81f-4ab8-8a78-184cba8269f9', '23c4a34f-53c5-44e3-aca6-a6733358e906');
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Country",
                schema: "Users",
                table: "User");
        }
    }
}
