using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Moves Communications from "Rule + Template + Partner" to "NotificationType + NotificationTemplate
    /// + channel". Existing rows are renamed in place (same ids), so RuleIds already held by callers
    /// keep resolving as NotificationTypeIds:
    /// <list type="bullet">
    /// <item>Rule -> NotificationType (Type -> Category; a snake_case Key and EnabledChannels added).</item>
    /// <item>Template -> NotificationTemplate (RuleId -> NotificationTypeId, Title -> Variant,
    /// Value -> Body, Partner -> Channel). InHouse/SendGrid become email, Push (which only ever wrote
    /// an inbox message) becomes in_app. The historical "wellcome" title becomes the "default" variant.</item>
    /// <item>New tables: TemplateSelectionRule, Notification and NotificationDelivery.</item>
    /// </list>
    /// </summary>
    public partial class NotificationModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Template_Rule_RuleId",
                schema: "Communication",
                table: "Template");

            migrationBuilder.DropIndex(
                name: "IX_Template_RuleId",
                schema: "Communication",
                table: "Template");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Template",
                schema: "Communication",
                table: "Template");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Rule",
                schema: "Communication",
                table: "Rule");

            // NotificationType (formerly Rule)
            migrationBuilder.RenameTable(
                name: "Rule",
                schema: "Communication",
                newName: "NotificationType",
                newSchema: "Communication");

            migrationBuilder.RenameColumn(
                name: "Type",
                schema: "Communication",
                table: "NotificationType",
                newName: "Category");

            migrationBuilder.AddColumn<string>(
                name: "Key",
                schema: "Communication",
                table: "NotificationType",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EnabledChannels",
                schema: "Communication",
                table: "NotificationType",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "email");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                schema: "Communication",
                table: "NotificationType",
                type: "datetime2",
                nullable: true);

            // NotificationTemplate (formerly Template)
            migrationBuilder.RenameTable(
                name: "Template",
                schema: "Communication",
                newName: "NotificationTemplate",
                newSchema: "Communication");

            migrationBuilder.RenameColumn(
                name: "RuleId",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "NotificationTypeId");

            migrationBuilder.RenameColumn(
                name: "Title",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "Variant");

            migrationBuilder.RenameColumn(
                name: "Value",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "Body");

            migrationBuilder.RenameColumn(
                name: "Partner",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "Channel");

            migrationBuilder.AlterColumn<string>(
                name: "Subject",
                schema: "Communication",
                table: "NotificationTemplate",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50);

            // Data: channels, variants, keys, enabled channels and one default per type/channel/language.
            migrationBuilder.Sql("""
                UPDATE [Communication].[NotificationTemplate]
                SET [Channel] = CASE [Channel] WHEN 1 THEN 1 WHEN 2 THEN 1 WHEN 3 THEN 3 ELSE [Channel] END;

                UPDATE [Communication].[NotificationTemplate]
                SET [Variant] = 'default'
                WHERE [Variant] = 'wellcome';

                UPDATE [Communication].[NotificationType]
                SET [Key] = CASE [Id]
                    WHEN 'acb860a5-1af6-4b03-afae-e290dfcac7d4' THEN 'signup_verification_code'
                    WHEN '875725eb-683a-4f33-b27f-32489d127e4b' THEN 'welcome'
                    WHEN 'ef680a94-c366-4d8a-92a4-65ed8c8fc807' THEN 'account_invite'
                    ELSE 'type_' + LOWER(REPLACE(CONVERT(nvarchar(36), [Id]), '-', ''))
                END;

                UPDATE t
                SET [EnabledChannels] = COALESCE((
                    SELECT STRING_AGG(c.[Name], ',') WITHIN GROUP (ORDER BY c.[Channel])
                    FROM (
                        SELECT DISTINCT x.[Channel],
                            CASE x.[Channel] WHEN 1 THEN 'email' WHEN 2 THEN 'push' WHEN 3 THEN 'in_app' END AS [Name]
                        FROM [Communication].[NotificationTemplate] x
                        WHERE x.[NotificationTypeId] = t.[Id] AND x.[Channel] IN (1, 2, 3)
                    ) c), 'email')
                FROM [Communication].[NotificationType] t;

                UPDATE [Communication].[NotificationTemplate]
                SET [IsDefault] = CASE WHEN [Variant] = 'default' THEN 1 ELSE 0 END;

                WITH ranked AS (
                    SELECT [IsDefault],
                        ROW_NUMBER() OVER (PARTITION BY [NotificationTypeId], [Channel], [ContentLanguage]
                                           ORDER BY [CreatedAt], [Id]) AS rn,
                        SUM(CAST([IsDefault] AS int)) OVER (PARTITION BY [NotificationTypeId], [Channel], [ContentLanguage]) AS defaults
                    FROM [Communication].[NotificationTemplate])
                UPDATE ranked SET [IsDefault] = 1 WHERE rn = 1 AND defaults = 0;
                """);

            migrationBuilder.AddPrimaryKey(
                name: "PK_NotificationType",
                schema: "Communication",
                table: "NotificationType",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_NotificationTemplate",
                schema: "Communication",
                table: "NotificationTemplate",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationType_Key",
                schema: "Communication",
                table: "NotificationType",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationTemplate_NotificationTypeId",
                schema: "Communication",
                table: "NotificationTemplate",
                column: "NotificationTypeId");

            migrationBuilder.AddForeignKey(
                name: "FK_NotificationTemplate_NotificationType_NotificationTypeId",
                schema: "Communication",
                table: "NotificationTemplate",
                column: "NotificationTypeId",
                principalSchema: "Communication",
                principalTable: "NotificationType",
                principalColumn: "Id");

            migrationBuilder.CreateTable(
                name: "TemplateSelectionRule",
                schema: "Communication",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NotificationTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(70)", maxLength: 70, nullable: false),
                    Variant = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Channel = table.Column<int>(type: "int", nullable: true),
                    StartMonth = table.Column<int>(type: "int", nullable: false),
                    StartDay = table.Column<int>(type: "int", nullable: false),
                    EndMonth = table.Column<int>(type: "int", nullable: false),
                    EndDay = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TemplateSelectionRule", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TemplateSelectionRule_NotificationType_NotificationTypeId",
                        column: x => x.NotificationTypeId,
                        principalSchema: "Communication",
                        principalTable: "NotificationType",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Notification",
                schema: "Communication",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NotificationTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TypeKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RecipientId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecipientEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                    ContentLanguage = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    RequestedVariant = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ValuesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Trigger = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notification", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NotificationDelivery",
                schema: "Communication",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NotificationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Channel = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Variant = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationDelivery", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotificationDelivery_Notification_NotificationId",
                        column: x => x.NotificationId,
                        principalSchema: "Communication",
                        principalTable: "Notification",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TemplateSelectionRule_NotificationTypeId",
                schema: "Communication",
                table: "TemplateSelectionRule",
                column: "NotificationTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Notification_CreatedAt",
                schema: "Communication",
                table: "Notification",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Notification_IdempotencyKey",
                schema: "Communication",
                table: "Notification",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notification_RecipientId",
                schema: "Communication",
                table: "Notification",
                column: "RecipientId");

            migrationBuilder.CreateIndex(
                name: "IX_Notification_TypeKey",
                schema: "Communication",
                table: "Notification",
                column: "TypeKey");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationDelivery_NotificationId_Channel",
                schema: "Communication",
                table: "NotificationDelivery",
                columns: new[] { "NotificationId", "Channel" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NotificationDelivery",
                schema: "Communication");

            migrationBuilder.DropTable(
                name: "Notification",
                schema: "Communication");

            migrationBuilder.DropTable(
                name: "TemplateSelectionRule",
                schema: "Communication");

            migrationBuilder.DropForeignKey(
                name: "FK_NotificationTemplate_NotificationType_NotificationTypeId",
                schema: "Communication",
                table: "NotificationTemplate");

            migrationBuilder.DropIndex(
                name: "IX_NotificationTemplate_NotificationTypeId",
                schema: "Communication",
                table: "NotificationTemplate");

            migrationBuilder.DropIndex(
                name: "IX_NotificationType_Key",
                schema: "Communication",
                table: "NotificationType");

            migrationBuilder.DropPrimaryKey(
                name: "PK_NotificationTemplate",
                schema: "Communication",
                table: "NotificationTemplate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_NotificationType",
                schema: "Communication",
                table: "NotificationType");

            // Push templates have no Partner equivalent; in_app maps back to the Push partner (inbox message).
            migrationBuilder.Sql("""
                DELETE FROM [Communication].[NotificationTemplate] WHERE [Channel] = 2;

                UPDATE [Communication].[NotificationTemplate]
                SET [Variant] = 'wellcome'
                WHERE [Variant] = 'default';

                UPDATE [Communication].[NotificationTemplate]
                SET [Subject] = LEFT([Subject], 50);
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Subject",
                schema: "Communication",
                table: "NotificationTemplate",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.RenameColumn(
                name: "Channel",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "Partner");

            migrationBuilder.RenameColumn(
                name: "Body",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "Value");

            migrationBuilder.RenameColumn(
                name: "Variant",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "Title");

            migrationBuilder.RenameColumn(
                name: "NotificationTypeId",
                schema: "Communication",
                table: "NotificationTemplate",
                newName: "RuleId");

            migrationBuilder.RenameTable(
                name: "NotificationTemplate",
                schema: "Communication",
                newName: "Template",
                newSchema: "Communication");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                schema: "Communication",
                table: "NotificationType");

            migrationBuilder.DropColumn(
                name: "EnabledChannels",
                schema: "Communication",
                table: "NotificationType");

            migrationBuilder.DropColumn(
                name: "Key",
                schema: "Communication",
                table: "NotificationType");

            migrationBuilder.RenameColumn(
                name: "Category",
                schema: "Communication",
                table: "NotificationType",
                newName: "Type");

            migrationBuilder.RenameTable(
                name: "NotificationType",
                schema: "Communication",
                newName: "Rule",
                newSchema: "Communication");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Rule",
                schema: "Communication",
                table: "Rule",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Template",
                schema: "Communication",
                table: "Template",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_Template_RuleId",
                schema: "Communication",
                table: "Template",
                column: "RuleId");

            migrationBuilder.AddForeignKey(
                name: "FK_Template_Rule_RuleId",
                schema: "Communication",
                table: "Template",
                column: "RuleId",
                principalSchema: "Communication",
                principalTable: "Rule",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
