using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the verification e-mail's link opens the sign-up with the code filled in, and no longer promises to
    /// confirm with one click (the terms still have to be accepted on the page).
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207200000_VerificationLinkCarriesTheCode")]
    public partial class VerificationLinkCarriesTheCode : Migration
    {
        internal static readonly (string From, string To)[] Replacements =
        [
            ("<app_url>/onboarding\"", "<app_url>/onboarding?code=<code>\""),
            // Drafts are JSON, where the quote of the attribute is escaped.
            ("<app_url>/onboarding\\\"", "<app_url>/onboarding?code=<code>\\\""),
            ("Confirmar com um clique", "Continuar cadastro"),
            ("Confirm with one click", "Continue sign-up"),
            ("Confirmar con un clic", "Continuar registro"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column) in new[] { ("NotificationTemplate", "Body"), ("NotificationType", "DraftJson") })
            {
                var replaced = $"[{column}] COLLATE Latin1_General_CS_AS";
                foreach (var (from, to) in Replacements)
                {
                    replaced = $"REPLACE({replaced}, N'{from}', N'{to}')";
                }

                migrationBuilder.Sql($"""
                    UPDATE [Communication].[{table}]
                    SET [{column}] = {replaced}
                    WHERE [{column}] LIKE N'%/onboarding%';
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reverted: the previous link ignored the code.
        }
    }
}
