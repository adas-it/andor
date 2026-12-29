using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Chat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddChatTopicSubjects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "MovementId",
                schema: "Chat",
                table: "Topics",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<DateTime>(
                name: "ArchiveOfferDismissedAt",
                schema: "Chat",
                table: "Topics",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubjectDeletedAt",
                schema: "Chat",
                table: "Topics",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SubjectId",
                schema: "Chat",
                table: "Topics",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "SubjectName",
                schema: "Chat",
                table: "Topics",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubjectType",
                schema: "Chat",
                table: "Topics",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql(
                "UPDATE [Chat].[Topics] SET [SubjectType] = 1, [SubjectId] = [MovementId] WHERE [MovementId] IS NOT NULL AND [SubjectId] = '00000000-0000-0000-0000-000000000000';");

            migrationBuilder.CreateIndex(
                name: "IX_Topics_AccountId_SubjectType_SubjectId",
                schema: "Chat",
                table: "Topics",
                columns: new[] { "AccountId", "SubjectType", "SubjectId" },
                unique: true,
                filter: "[SubjectType] IN (2, 3)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Topics_AccountId_SubjectType_SubjectId",
                schema: "Chat",
                table: "Topics");

            migrationBuilder.DropColumn(
                name: "ArchiveOfferDismissedAt",
                schema: "Chat",
                table: "Topics");

            migrationBuilder.DropColumn(
                name: "SubjectDeletedAt",
                schema: "Chat",
                table: "Topics");

            migrationBuilder.DropColumn(
                name: "SubjectId",
                schema: "Chat",
                table: "Topics");

            migrationBuilder.DropColumn(
                name: "SubjectName",
                schema: "Chat",
                table: "Topics");

            migrationBuilder.DropColumn(
                name: "SubjectType",
                schema: "Chat",
                table: "Topics");

            migrationBuilder.AlterColumn<Guid>(
                name: "MovementId",
                schema: "Chat",
                table: "Topics",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
