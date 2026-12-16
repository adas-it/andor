using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BudgetAreas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The default spending subcategory "Mesada Pessoal" (personal-allowance) of "personal": the default area
            // "Gastos pessoais" links it. New accounts get it with the other templates; the existing ones that have the
            // personal category are linked here, after what they have. No default payment method.
            migrationBuilder.Sql(@"
                DECLARE @Id uniqueidentifier = '8d2f4b6a-3c1e-4f7a-9b5d-2e6c8a1f0b47';
                DECLARE @Personal uniqueidentifier = '2a266c4f-ad87-4f77-825b-1945b503a393';

                -- After a Down the row is still there, soft deleted.
                IF EXISTS (SELECT 1 FROM [Accounts].[SubCategory] WHERE [Id] = @Id)
                    UPDATE [Accounts].[SubCategory] SET [IsDeleted] = 0 WHERE [Id] = @Id;
                ELSE
                    INSERT INTO [Accounts].[SubCategory] ([Id], [Owner], [Name], [Description], [CategoryId], [DefaultPaymentMethodId])
                    VALUES (@Id, NULL, 'personal-allowance', '', @Personal, NULL);

                INSERT INTO [Accounts].[AccountSubCategory] ([AccountId], [SubCategoryId], [Order])
                SELECT c.[AccountId], @Id,
                    ISNULL((SELECT MAX(s.[Order]) FROM [Accounts].[AccountSubCategory] s WHERE s.[AccountId] = c.[AccountId]), 0) + 1
                FROM [Accounts].[AccountCategory] c
                WHERE c.[CategoryId] = @Personal
                  AND NOT EXISTS (SELECT 1 FROM [Accounts].[AccountSubCategory] x WHERE x.[AccountId] = c.[AccountId] AND x.[SubCategoryId] = @Id);
            ");

            migrationBuilder.CreateTable(
                name: "BudgetArea",
                schema: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(287)", maxLength: 287, nullable: false),
                    Color = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: false),
                    Percent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    IsSavings = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetArea", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BudgetArea_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "Accounts",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BudgetAreaSubCategory",
                schema: "Accounts",
                columns: table => new
                {
                    BudgetAreaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetAreaSubCategory", x => new { x.BudgetAreaId, x.SubCategoryId });
                    table.ForeignKey(
                        name: "FK_BudgetAreaSubCategory_BudgetArea_BudgetAreaId",
                        column: x => x.BudgetAreaId,
                        principalSchema: "Accounts",
                        principalTable: "BudgetArea",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BudgetAreaSubCategory_SubCategory_SubCategoryId",
                        column: x => x.SubCategoryId,
                        principalSchema: "Accounts",
                        principalTable: "SubCategory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BudgetArea_AccountId",
                schema: "Accounts",
                table: "BudgetArea",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetAreaSubCategory_AccountId_SubCategoryId",
                schema: "Accounts",
                table: "BudgetAreaSubCategory",
                columns: new[] { "AccountId", "SubCategoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BudgetAreaSubCategory_SubCategoryId",
                schema: "Accounts",
                table: "BudgetAreaSubCategory",
                column: "SubCategoryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BudgetAreaSubCategory",
                schema: "Accounts");

            migrationBuilder.DropTable(
                name: "BudgetArea",
                schema: "Accounts");

            // Soft delete, so a movement that points to it keeps a valid reference.
            migrationBuilder.Sql(@"
                DECLARE @Id uniqueidentifier = '8d2f4b6a-3c1e-4f7a-9b5d-2e6c8a1f0b47';

                DELETE FROM [Accounts].[AccountSubCategory] WHERE [SubCategoryId] = @Id;
                UPDATE [Accounts].[SubCategory] SET [IsDeleted] = 1 WHERE [Id] = @Id;
            ");
        }
    }
}
