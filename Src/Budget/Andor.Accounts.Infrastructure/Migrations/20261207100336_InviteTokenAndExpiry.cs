using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <summary>
    /// Epic #278: invites get <c>CreatedAt</c>, <c>ExpiresAt</c> and the SHA-256 of their link token (<c>TokenHash</c>).
    /// Backfill: <c>CreatedAt</c> is the date of the invite's "invited" history line (or now when there is none); invites
    /// still pending expire 7 days from now, answered or cancelled ones 7 days after their creation. Existing invites
    /// have no token: they are answered while signed in until someone resends them.
    /// </summary>
    public partial class InviteTokenAndExpiry : Migration
    {
        /// <summary>The backfill of the new dates; public for the migration tests.</summary>
        public const string BackfillSql = @"
UPDATE i SET i.[CreatedAt] = COALESCE(
    (SELECT MAX(e.[OccurredAt]) FROM [Accounts].[AccountEvent] e
     WHERE e.[AccountId] = i.[AccountId] AND e.[Kind] = 'members' AND e.[Action] = 'invited'
       AND (e.[RefId] = i.[Id] OR (i.[Email] IS NULL AND e.[RefId] = i.[UserId]))),
    SYSUTCDATETIME())
FROM [Accounts].[Invite] i;

UPDATE [Accounts].[Invite]
SET [ExpiresAt] = CASE WHEN [IsActive] = 1 AND [IsAccepted] = 0
                       THEN DATEADD(day, 7, SYSUTCDATETIME())
                       ELSE DATEADD(day, 7, [CreatedAt]) END;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                schema: "Accounts",
                table: "Invite",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                schema: "Accounts",
                table: "Invite",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "TokenHash",
                schema: "Accounts",
                table: "Invite",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);

            migrationBuilder.Sql(BackfillSql);

            migrationBuilder.CreateIndex(
                name: "IX_Invite_TokenHash",
                schema: "Accounts",
                table: "Invite",
                column: "TokenHash",
                unique: true,
                filter: "[TokenHash] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invite_TokenHash",
                schema: "Accounts",
                table: "Invite");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                schema: "Accounts",
                table: "Invite");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                schema: "Accounts",
                table: "Invite");

            migrationBuilder.DropColumn(
                name: "TokenHash",
                schema: "Accounts",
                table: "Invite");
        }
    }
}
