using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EncryptedTextColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "SubCategory",
                type: "nvarchar(327)",
                maxLength: 327,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(70)",
                oldMaxLength: 70);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "nvarchar(527)",
                maxLength: 527,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "nvarchar(2047)",
                maxLength: 2047,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                schema: "Accounts",
                table: "FinancialMovementLine",
                type: "nvarchar(1047)",
                maxLength: 1047,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(250)",
                oldMaxLength: 250,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FileName",
                schema: "Accounts",
                table: "FinancialMovementEvent",
                type: "nvarchar(847)",
                maxLength: 847,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FileName",
                schema: "Accounts",
                table: "FinancialMovementAttachment",
                type: "nvarchar(847)",
                maxLength: 847,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(527)",
                maxLength: 527,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(1047)",
                maxLength: 1047,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(250)",
                oldMaxLength: 250,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "Category",
                type: "nvarchar(327)",
                maxLength: 327,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(70)",
                oldMaxLength: 70);

            migrationBuilder.AlterColumn<string>(
                name: "Subject",
                schema: "Accounts",
                table: "AccountEvent",
                type: "nvarchar(847)",
                maxLength: 847,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Meta",
                schema: "Accounts",
                table: "AccountEvent",
                type: "nvarchar(1247)",
                maxLength: 1247,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(300)",
                oldMaxLength: 300,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "SubCategory",
                type: "nvarchar(70)",
                maxLength: 70,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(327)",
                oldMaxLength: 327);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(527)",
                oldMaxLength: 527);

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                schema: "Accounts",
                table: "RecurringMovement",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(2047)",
                oldMaxLength: 2047,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                schema: "Accounts",
                table: "FinancialMovementLine",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1047)",
                oldMaxLength: 1047,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FileName",
                schema: "Accounts",
                table: "FinancialMovementEvent",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(847)",
                oldMaxLength: 847,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "FileName",
                schema: "Accounts",
                table: "FinancialMovementAttachment",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(847)",
                oldMaxLength: 847);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(527)",
                oldMaxLength: 527);

            migrationBuilder.AlterColumn<string>(
                name: "Description",
                schema: "Accounts",
                table: "FinancialMovement",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1047)",
                oldMaxLength: 1047,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                schema: "Accounts",
                table: "Category",
                type: "nvarchar(70)",
                maxLength: 70,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(327)",
                oldMaxLength: 327);

            migrationBuilder.AlterColumn<string>(
                name: "Subject",
                schema: "Accounts",
                table: "AccountEvent",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(847)",
                oldMaxLength: 847,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Meta",
                schema: "Accounts",
                table: "AccountEvent",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1247)",
                oldMaxLength: 1247,
                oldNullable: true);
        }
    }
}
