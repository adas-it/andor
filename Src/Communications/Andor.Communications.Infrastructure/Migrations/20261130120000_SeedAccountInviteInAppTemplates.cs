using System;
using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the <c>account_invite</c> type (Accounts' member invites) gets In-app (3) templates in br/en/es and
    /// the in_app channel, so an invitee who already has a login sees the invite in the bell besides the e-mail.
    /// Placeholders filled by Accounts: &lt;inviter_name&gt;, &lt;account_name&gt;, &lt;access_level&gt;.
    /// Inserts nothing if the type does not exist.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261130120000_SeedAccountInviteInAppTemplates")]
    public partial class SeedAccountInviteInAppTemplates : Migration
    {
        private static readonly Guid AccountInviteTypeId = new("ef680a94-c366-4d8a-92a4-65ed8c8fc807");

        // Id, ContentLanguage, Subject, Body
        private static readonly object[][] Templates =
        [
            new object[] { new Guid("a1c17e00-0000-4000-8000-000000000001"), "br", "Convite para a conta \"<account_name>\"",
                "<inviter_name> convidou você para a conta \"<account_name>\" com acesso <access_level>. Abra Convites para aceitar ou recusar." },
            new object[] { new Guid("a1c17e00-0000-4000-8000-000000000002"), "en", "Invite to the \"<account_name>\" account",
                "<inviter_name> invited you to the \"<account_name>\" account with <access_level> access. Open Invites to accept or decline." },
            new object[] { new Guid("a1c17e00-0000-4000-8000-000000000003"), "es", "Invitación a la cuenta \"<account_name>\"",
                "<inviter_name> te invitó a la cuenta \"<account_name>\" con acceso <access_level>. Abre Invitaciones para aceptar o rechazar." },
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var t in Templates)
            {
                var subject = ((string)t[2]).Replace("'", "''");
                var body = ((string)t[3]).Replace("'", "''");
                migrationBuilder.Sql($@"
IF EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Id] = '{AccountInviteTypeId}')
   AND NOT EXISTS (SELECT 1 FROM [Communication].[NotificationTemplate] WHERE [Id] = '{t[0]}')
   AND NOT EXISTS (SELECT 1 FROM [Communication].[NotificationTemplate]
                   WHERE [NotificationTypeId] = '{AccountInviteTypeId}' AND [Channel] = 3
                     AND [ContentLanguage] = '{t[1]}' AND [Variant] = 'default')
INSERT INTO [Communication].[NotificationTemplate]
    ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
VALUES
    ('{t[0]}', '{AccountInviteTypeId}', 3, '{t[1]}', 'default', N'{subject}', N'{body}', 1, '2026-11-30 12:00:00');");
            }

            migrationBuilder.Sql($@"
UPDATE [Communication].[NotificationType]
SET [EnabledChannels] = CASE WHEN [EnabledChannels] = '' THEN 'in_app' ELSE [EnabledChannels] + ',in_app' END
WHERE [Id] = '{AccountInviteTypeId}'
  AND ',' + [EnabledChannels] + ',' NOT LIKE '%,in_app,%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM [Communication].[NotificationTemplate]
WHERE [Id] IN ('a1c17e00-0000-4000-8000-000000000001', 'a1c17e00-0000-4000-8000-000000000002', 'a1c17e00-0000-4000-8000-000000000003');");

            migrationBuilder.Sql($@"
UPDATE [Communication].[NotificationType]
SET [EnabledChannels] = REPLACE(REPLACE([EnabledChannels], ',in_app', ''), 'in_app,', '')
WHERE [Id] = '{AccountInviteTypeId}';");
        }
    }
}
