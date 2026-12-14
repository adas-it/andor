using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CashbackRewardsSubCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The income subcategory a card credit (cashback, bank campaign) is filed under. New accounts get it with the
            // other templates; the existing ones that have the income category are linked here, after what they have.
            // No default payment method: picking it must not move a card credit away from the card.
            migrationBuilder.Sql(@"
                DECLARE @Id uniqueidentifier = '5b0f6c2e-8a51-4f6e-9d3a-7c1b2e4a9f10';
                DECLARE @Income uniqueidentifier = '6bb017a1-7e65-4d38-a7bb-347e25c656f3';

                -- After a Down the row is still there, soft deleted.
                IF EXISTS (SELECT 1 FROM [Accounts].[SubCategory] WHERE [Id] = @Id)
                    UPDATE [Accounts].[SubCategory] SET [IsDeleted] = 0 WHERE [Id] = @Id;
                ELSE
                    INSERT INTO [Accounts].[SubCategory] ([Id], [Owner], [Name], [Description], [CategoryId], [DefaultPaymentMethodId])
                    VALUES (@Id, NULL, 'cashback-rewards', '', @Income, NULL);

                INSERT INTO [Accounts].[AccountSubCategory] ([AccountId], [SubCategoryId], [Order])
                SELECT c.[AccountId], @Id,
                    ISNULL((SELECT MAX(s.[Order]) FROM [Accounts].[AccountSubCategory] s WHERE s.[AccountId] = c.[AccountId]), 0) + 1
                FROM [Accounts].[AccountCategory] c
                WHERE c.[CategoryId] = @Income;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Soft delete, so a movement that points to it keeps a valid reference.
            migrationBuilder.Sql(@"
                DECLARE @Id uniqueidentifier = '5b0f6c2e-8a51-4f6e-9d3a-7c1b2e4a9f10';

                DELETE FROM [Accounts].[AccountSubCategory] WHERE [SubCategoryId] = @Id;
                UPDATE [Accounts].[SubCategory] SET [IsDeleted] = 1 WHERE [Id] = @Id;
            ");
        }
    }
}
