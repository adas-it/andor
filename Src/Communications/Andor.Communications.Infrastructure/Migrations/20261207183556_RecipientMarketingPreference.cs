using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RecipientMarketingPreference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MarketingPreference",
                schema: "Communication",
                table: "Recipient",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnsubscribeToken",
                schema: "Communication",
                table: "Recipient",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            // one token per existing recipient, before the unique index
            migrationBuilder.Sql(
                "UPDATE [Communication].[Recipient] SET [UnsubscribeToken] = LOWER(CONVERT(varchar(64), CRYPT_GEN_RANDOM(32), 2));");

            migrationBuilder.CreateIndex(
                name: "IX_Recipient_UnsubscribeToken",
                schema: "Communication",
                table: "Recipient",
                column: "UnsubscribeToken",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Recipient_UnsubscribeToken",
                schema: "Communication",
                table: "Recipient");

            migrationBuilder.DropColumn(
                name: "MarketingPreference",
                schema: "Communication",
                table: "Recipient");

            migrationBuilder.DropColumn(
                name: "UnsubscribeToken",
                schema: "Communication",
                table: "Recipient");
        }
    }
}
