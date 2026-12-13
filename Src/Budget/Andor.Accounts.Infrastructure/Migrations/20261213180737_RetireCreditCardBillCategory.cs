using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RetireCreditCardBillCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // "Credit card bill" as a category would count the purchases twice: a bill is paid with an invoice payment.
            // Soft delete, so a movement that still points to it keeps a valid reference.
            migrationBuilder.Sql(@"
                DECLARE @Retired uniqueidentifier = '36266214-f43d-4470-839d-ecd58380d0ef';

                DELETE FROM [Accounts].[AccountSubCategory] WHERE [SubCategoryId] = @Retired;
                UPDATE [Accounts].[SubCategory] SET [IsDeleted] = 1 WHERE [Id] = @Retired;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                UPDATE [Accounts].[SubCategory] SET [IsDeleted] = 0 WHERE [Id] = '36266214-f43d-4470-839d-ecd58380d0ef';
            ");
        }
    }
}
