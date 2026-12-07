using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CategoryActiveAndRetiredCardBills : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                schema: "Accounts",
                table: "AccountSubCategory",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                schema: "Accounts",
                table: "AccountCategory",
                type: "bit",
                nullable: false,
                defaultValue: true);

            // The "credit card bill this month / next month" templates gave way to credit cards.
            migrationBuilder.Sql(@"
                DECLARE @Retired TABLE ([Id] uniqueidentifier PRIMARY KEY);
                INSERT INTO @Retired VALUES ('b72a24e3-7c5f-4790-9a3b-959ddf3c8315'), ('93cef651-35c5-4486-81e4-a61962695b81');

                UPDATE [Accounts].[SubCategory] SET [DefaultPaymentMethodId] = NULL
                WHERE [DefaultPaymentMethodId] IN (SELECT [Id] FROM @Retired);
                UPDATE [Accounts].[AccountSubCategory] SET [DefaultPaymentMethodId] = NULL
                WHERE [DefaultPaymentMethodId] IN (SELECT [Id] FROM @Retired);
                DELETE FROM [Accounts].[AccountPaymentMethod] WHERE [PaymentMethodId] IN (SELECT [Id] FROM @Retired);
                UPDATE [Accounts].[PaymentMethod] SET [IsDeleted] = 1 WHERE [Id] IN (SELECT [Id] FROM @Retired);
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsActive",
                schema: "Accounts",
                table: "AccountSubCategory");

            migrationBuilder.DropColumn(
                name: "IsActive",
                schema: "Accounts",
                table: "AccountCategory");
        }
    }
}
