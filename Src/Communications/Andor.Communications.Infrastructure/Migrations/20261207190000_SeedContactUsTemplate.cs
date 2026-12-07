using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the <c>contact_us</c> type, the e-mail the team gets from "Contact us".
    /// Placeholders: &lt;subject_text&gt; (subject line), &lt;name&gt;, &lt;email&gt;, &lt;subject&gt;, &lt;message&gt;.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207190000_SeedContactUsTemplate")]
    public partial class SeedContactUsTemplate : Migration
    {
        private const string TypeId = "c0c7ac70-0000-4000-8000-000000000001";
        private const string TemplateId = "c0c7ac70-0000-4000-8000-000000000002";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'contact_us')
BEGIN
    INSERT INTO [Communication].[NotificationType]
        ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('{TypeId}', 'contact_us', N'Contact us', 1, 'email', '2026-12-07 19:00:00', '2026-12-07 19:00:00');

    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('{TemplateId}', '{TypeId}', 1, 'br', 'default', N'[Lareo] <subject_text>',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Fale conosco</h2><p><b>De:</b> <name> (<a href=""mailto:<email>""><email></a>)</p><p><b>Assunto:</b> <subject></p><p style=""border-left:3px solid #009688;padding-left:12px""><message></p></div>', 1, '2026-12-07 19:00:00');
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
DELETE FROM [Communication].[NotificationTemplate] WHERE [Id] = '{TemplateId}';
DELETE FROM [Communication].[NotificationType] WHERE [Id] = '{TypeId}';");
        }
    }
}
