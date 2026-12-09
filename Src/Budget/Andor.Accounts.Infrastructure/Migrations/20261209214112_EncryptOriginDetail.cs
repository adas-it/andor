using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EncryptOriginDetail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "OriginDetail",
                schema: "Accounts",
                table: "FinancialMovementEvent",
                type: "nvarchar(1087)",
                maxLength: 1087,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(260)",
                oldMaxLength: 260,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "OriginDetail",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(1087)",
                maxLength: 1087,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(260)",
                oldMaxLength: 260,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "OriginDetail",
                schema: "Accounts",
                table: "FinancialMovementEvent",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1087)",
                oldMaxLength: 1087,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "OriginDetail",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1087)",
                oldMaxLength: 1087,
                oldNullable: true);
        }
    }
}
