using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MovementsList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancialMovement_SubCategory_SubCategoryId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.AlterColumn<Guid>(
                name: "SubCategoryId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeletedByUserId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InstallmentGroupId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InstallmentNumber",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InstallmentTotal",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InvoiceCardId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InvoiceYear",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Origin",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "OriginDetail",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecurrenceId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedByUserId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FinancialMovementAttachment",
                schema: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FinancialMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    BlobName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UploadedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancialMovementAttachment", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FinancialMovementEvent",
                schema: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FinancialMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Action = table.Column<int>(type: "int", nullable: false),
                    Origin = table.Column<int>(type: "int", nullable: false),
                    OriginDetail = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    DiffsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RevertOfEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BeforeJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancialMovementEvent", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FinancialMovementLine",
                schema: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FinancialMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Value = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    Order = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancialMovementLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinancialMovementLine_FinancialMovement_FinancialMovementId",
                        column: x => x.FinancialMovementId,
                        principalSchema: "Accounts",
                        principalTable: "FinancialMovement",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FinancialMovementLine_SubCategory_SubCategoryId",
                        column: x => x.SubCategoryId,
                        principalSchema: "Accounts",
                        principalTable: "SubCategory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_Date",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "InvoiceCardId", "InvoiceYear", "InvoiceMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "PaymentMethodId", "InvoiceYear", "InvoiceMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementAttachment_AccountId",
                schema: "Accounts",
                table: "FinancialMovementAttachment",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementAttachment_FinancialMovementId",
                schema: "Accounts",
                table: "FinancialMovementAttachment",
                column: "FinancialMovementId");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementEvent_FinancialMovementId_OccurredAt",
                schema: "Accounts",
                table: "FinancialMovementEvent",
                columns: new[] { "FinancialMovementId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementLine_FinancialMovementId",
                schema: "Accounts",
                table: "FinancialMovementLine",
                column: "FinancialMovementId");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementLine_SubCategoryId",
                schema: "Accounts",
                table: "FinancialMovementLine",
                column: "SubCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_FinancialMovement_SubCategory_SubCategoryId",
                schema: "Accounts",
                table: "FinancialMovement",
                column: "SubCategoryId",
                principalSchema: "Accounts",
                principalTable: "SubCategory",
                principalColumn: "Id");

            // Existing movements: name from the description, type from the category, author = the account owner,
            // created at = the movement date, origin manual. Card purchases did not exist before (no invoice to fill).
            migrationBuilder.Sql(@"
                UPDATE fm SET fm.[Name] = LEFT(COALESCE(NULLIF(LTRIM(RTRIM(fm.[Description])), ''), N'Movimento'), 120)
                FROM [Accounts].[FinancialMovement] fm WHERE fm.[Name] = '' OR fm.[Name] IS NULL;

                UPDATE fm SET fm.[Type] = c.[Type]
                FROM [Accounts].[FinancialMovement] fm
                JOIN [Accounts].[SubCategory] s ON s.[Id] = fm.[SubCategoryId]
                JOIN [Accounts].[Category] c ON c.[Id] = s.[CategoryId]
                WHERE fm.[Type] = 0;

                UPDATE fm SET fm.[CreatedByUserId] = owner.[UserId]
                FROM [Accounts].[FinancialMovement] fm
                CROSS APPLY (SELECT TOP 1 au.[UserId] FROM [Accounts].[AccountUser] au
                             WHERE au.[AccountId] = fm.[AccountId] ORDER BY CASE WHEN au.[PermissionType] = 3 THEN 0 ELSE 1 END, au.[Order]) owner
                WHERE fm.[CreatedByUserId] = '00000000-0000-0000-0000-000000000000';

                UPDATE [Accounts].[FinancialMovement] SET [CreatedAt] = [Date] WHERE [CreatedAt] = '0001-01-01';
                UPDATE [Accounts].[FinancialMovement] SET [DeletedAt] = SYSUTCDATETIME() WHERE [IsDeleted] = 1 AND [DeletedAt] IS NULL;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancialMovement_SubCategory_SubCategoryId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropTable(
                name: "FinancialMovementAttachment",
                schema: "Accounts");

            migrationBuilder.DropTable(
                name: "FinancialMovementEvent",
                schema: "Accounts");

            migrationBuilder.DropTable(
                name: "FinancialMovementLine",
                schema: "Accounts");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_Date",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "DeletedByUserId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "InstallmentGroupId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "InstallmentNumber",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "InstallmentTotal",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "InvoiceCardId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "InvoiceYear",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "Name",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "Origin",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "OriginDetail",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "RecurrenceId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "Type",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropColumn(
                name: "UpdatedByUserId",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.AlterColumn<Guid>(
                name: "SubCategoryId",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId",
                schema: "Accounts",
                table: "FinancialMovement",
                column: "AccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_FinancialMovement_SubCategory_SubCategoryId",
                schema: "Accounts",
                table: "FinancialMovement",
                column: "SubCategoryId",
                principalSchema: "Accounts",
                principalTable: "SubCategory",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
