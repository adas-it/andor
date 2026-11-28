using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Admin editor support: draft/publish versioning on NotificationType, preview text on
    /// NotificationTemplate and test-send content on Notification. Types that already have templates
    /// are live today, so they start at published version 1.
    /// </summary>
    public partial class TemplateDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "DraftJson", schema: "Communication", table: "NotificationType",
                type: "nvarchar(max)", nullable: true);
            migrationBuilder.AddColumn<string>(name: "LastChangedBy", schema: "Communication", table: "NotificationType",
                type: "nvarchar(100)", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "LastChangedAt", schema: "Communication", table: "NotificationType",
                type: "datetime2", nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "PublishedAt", schema: "Communication", table: "NotificationType",
                type: "datetime2", nullable: true);
            migrationBuilder.AddColumn<int>(name: "PublishedVersion", schema: "Communication", table: "NotificationType",
                type: "int", nullable: false, defaultValue: 0);

            migrationBuilder.AddColumn<string>(name: "PreviewText", schema: "Communication", table: "NotificationTemplate",
                type: "nvarchar(300)", maxLength: 300, nullable: true);

            migrationBuilder.AddColumn<bool>(name: "IsTest", schema: "Communication", table: "Notification",
                type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<string>(name: "TestContentJson", schema: "Communication", table: "Notification",
                type: "nvarchar(max)", nullable: true);

            migrationBuilder.Sql(@"
UPDATE t SET PublishedVersion = 1, PublishedAt = COALESCE(t.UpdatedAt, t.CreatedAt)
FROM [Communication].[NotificationType] t
WHERE EXISTS (SELECT 1 FROM [Communication].[NotificationTemplate] x WHERE x.NotificationTypeId = t.Id);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "DraftJson", schema: "Communication", table: "NotificationType");
            migrationBuilder.DropColumn(name: "LastChangedBy", schema: "Communication", table: "NotificationType");
            migrationBuilder.DropColumn(name: "LastChangedAt", schema: "Communication", table: "NotificationType");
            migrationBuilder.DropColumn(name: "PublishedAt", schema: "Communication", table: "NotificationType");
            migrationBuilder.DropColumn(name: "PublishedVersion", schema: "Communication", table: "NotificationType");
            migrationBuilder.DropColumn(name: "PreviewText", schema: "Communication", table: "NotificationTemplate");
            migrationBuilder.DropColumn(name: "IsTest", schema: "Communication", table: "Notification");
            migrationBuilder.DropColumn(name: "TestContentJson", schema: "Communication", table: "Notification");
        }
    }
}
