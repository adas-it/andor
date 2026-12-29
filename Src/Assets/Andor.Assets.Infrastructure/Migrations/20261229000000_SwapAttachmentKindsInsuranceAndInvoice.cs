using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Assets.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SwapAttachmentKindsInsuranceAndInvoice : Migration
    {
        private const string SqlServerSwap =
            "UPDATE [Assets].[AssetAttachments] SET [Kind] = CASE [Kind] WHEN 3 THEN 4 WHEN 4 THEN 3 ELSE [Kind] END WHERE [Kind] IN (3, 4);";

        private const string SqliteSwap =
            "UPDATE AssetAttachments SET Kind = CASE Kind WHEN 3 THEN 4 WHEN 4 THEN 3 ELSE Kind END WHERE Kind IN (3, 4);";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite"
                ? SqliteSwap
                : SqlServerSwap);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.Sqlite"
                ? SqliteSwap
                : SqlServerSwap);
        }
    }
}
