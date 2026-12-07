using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class IncomeCategoryFirst : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Income opens the list; everything else keeps the order it had.
            migrationBuilder.Sql(@"
                WITH [Ranked] AS (
                    SELECT [Order], ROW_NUMBER() OVER (
                        PARTITION BY [AccountId]
                        ORDER BY CASE WHEN [CategoryId] = '6bb017a1-7e65-4d38-a7bb-347e25c656f3' THEN 0 ELSE 1 END, [Order]) AS [NewOrder]
                    FROM [Accounts].[AccountCategory])
                UPDATE [Ranked] SET [Order] = [NewOrder];
            ");

            // The seed stored an English sentence where the app expects the translation key.
            migrationBuilder.Sql(@"
                UPDATE [Accounts].[Category] SET [Description] = 'financial_income'
                WHERE [Id] = '6bb017a1-7e65-4d38-a7bb-347e25c656f3' AND [Description] = 'Financial Income';
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The order is only presentation: nothing to restore.
        }
    }
}
