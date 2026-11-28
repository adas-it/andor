using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// The admin editor only shows the "default" variant of a template, so the welcome test templates
    /// seeded by 20261120113000_SeedWelcomeTestPushTemplates (variant "test") were invisible there.
    /// They become the default Push/In-app templates of the welcome type. No channel is enabled on the
    /// type by this migration; real sends only start once Push/In-app are enabled and published.
    /// </summary>
    public partial class PromoteWelcomeTestTemplates : Migration
    {
        private const string Ids = "'7e570001-0000-4000-8000-000000000001','7e570002-0000-4000-8000-000000000002','7e570003-0000-4000-8000-000000000003','7e570004-0000-4000-8000-000000000004','7e570005-0000-4000-8000-000000000005','7e570006-0000-4000-8000-000000000006'";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
UPDATE [Communication].[NotificationTemplate]
SET [Variant] = 'default', [IsDefault] = 1
WHERE [Id] IN ({Ids})
  AND NOT EXISTS (
      SELECT 1 FROM [Communication].[NotificationTemplate] d
      WHERE d.[NotificationTypeId] = [NotificationTemplate].[NotificationTypeId]
        AND d.[Channel] = [NotificationTemplate].[Channel]
        AND d.[ContentLanguage] = [NotificationTemplate].[ContentLanguage]
        AND d.[Variant] = 'default'
        AND d.[Id] NOT IN ({Ids}));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
UPDATE [Communication].[NotificationTemplate]
SET [Variant] = 'test', [IsDefault] = 0
WHERE [Id] IN ({Ids});");
        }
    }
}
