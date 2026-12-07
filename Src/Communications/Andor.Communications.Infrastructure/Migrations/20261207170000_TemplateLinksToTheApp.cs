using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// The seeded e-mail templates linked to the placeholder site berry.finance. The links now point to the web app's
    /// pages through <c>&lt;app_url&gt;</c>, which the dispatcher fills with <c>App:PublicUrl</c>, so each environment
    /// links to its own front end:
    /// dashboard → /dashboard, e-mail verification → /onboarding, privacy → /privacy-policy, support → /contact-us, and
    /// e-mail preferences and unsubscribe → /profile (there is no unsubscribe page yet).
    /// <para>
    /// Only those addresses are replaced, in place and case-sensitively, so templates edited in the admin portal keep
    /// their other changes. The admin portal's unpublished drafts get the same replacements.
    /// </para>
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207170000_TemplateLinksToTheApp")]
    public partial class TemplateLinksToTheApp : Migration
    {
        /// <summary>Old address → new one, in order: the longer addresses before the ones they contain.</summary>
        internal static readonly (string From, string To)[] Links =
        [
            ("https://app.berry.finance/verificar?code=<code>", "<app_url>/onboarding"),
            // Drafts are JSON, where "<code>" may be escaped.
            ("https://app.berry.finance/verificar", "<app_url>/onboarding"),
            ("https://app.berry.finance/dashboard", "<app_url>/dashboard"),
            ("https://berry.finance/privacidade", "<app_url>/privacy-policy"),
            ("https://berry.finance/preferencias", "<app_url>/profile"),
            ("https://berry.finance/cancelar", "<app_url>/profile"),
            ("https://berry.finance/suporte", "<app_url>/contact-us"),
            // The support address is also shown as text.
            ("berry.finance/suporte", "<app_url>/contact-us"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column) in new[]
                     {
                         ("NotificationTemplate", "Body"),
                         ("NotificationTemplate", "PreviewText"),
                         ("NotificationType", "DraftJson"),
                     })
            {
                var replaced = $"[{column}] COLLATE Latin1_General_CS_AS";
                foreach (var (from, to) in Links)
                {
                    replaced = $"REPLACE({replaced}, N'{from}', N'{to}')";
                }

                migrationBuilder.Sql($"""
                    UPDATE [Communication].[{table}]
                    SET [{column}] = {replaced}
                    WHERE [{column}] COLLATE Latin1_General_CS_AS LIKE N'%berry.finance%';
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reverted: berry.finance was a placeholder site.
        }
    }
}
