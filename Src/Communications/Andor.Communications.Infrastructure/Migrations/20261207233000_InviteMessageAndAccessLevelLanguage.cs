using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only, on the <c>account_invite</c> templates: English and Spanish use their own access level placeholder, and
    /// the e-mails show the inviter's &lt;personal_message&gt; (nothing when empty).
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207233000_InviteMessageAndAccessLevelLanguage")]
    public partial class InviteMessageAndAccessLevelLanguage : Migration
    {
        private const string InviteTemplates = @"
FROM [Communication].[NotificationTemplate] t
JOIN [Communication].[NotificationType] n ON n.[Id] = t.[NotificationTypeId]
WHERE n.[Key] = 'account_invite'";

        private const string MessageBlock = @"<p style=""font-family:Arial,sans-serif;font-style:italic""><personal_message></p>";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var language in new[] { "en", "es" })
            {
                migrationBuilder.Sql($@"
UPDATE t SET [Subject] = REPLACE(t.[Subject], '<access_level>', '<access_level_{language}>'),
             [Body] = REPLACE(t.[Body], '<access_level>', '<access_level_{language}>'){InviteTemplates}
  AND t.[ContentLanguage] = '{language}';");
            }

            // Channel 1 is e-mail. Inside the body when the template is a whole document, at the end otherwise.
            migrationBuilder.Sql($@"
UPDATE t SET [Body] = CASE WHEN CHARINDEX('</body>', t.[Body]) > 0
        THEN REPLACE(t.[Body], '</body>', '{MessageBlock}</body>')
        ELSE t.[Body] + '{MessageBlock}' END{InviteTemplates}
  AND t.[Channel] = 1 AND CHARINDEX('<personal_message>', t.[Body]) = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
UPDATE t SET [Subject] = REPLACE(REPLACE(t.[Subject], '<access_level_en>', '<access_level>'), '<access_level_es>', '<access_level>'),
             [Body] = REPLACE(REPLACE(REPLACE(t.[Body], '<access_level_en>', '<access_level>'), '<access_level_es>', '<access_level>'),
                 '{MessageBlock}', ''){InviteTemplates};");
        }
    }
}
