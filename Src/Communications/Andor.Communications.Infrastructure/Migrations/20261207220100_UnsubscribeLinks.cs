using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the "Unsubscribe" link of the e-mails goes to the page that unsubscribes (it went to the profile).
    /// Only that link is changed; "Email preferences" keeps opening the profile.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207220100_UnsubscribeLinks")]
    public partial class UnsubscribeLinks : Migration
    {
        private const string Style = " style=\"color:#7C8FA0;text-decoration:underline;\">";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var replaced = "[Body] COLLATE Latin1_General_CS_AS";
            foreach (var label in new[] { "Unsubscribe", "Cancelar inscri\u00e7\u00e3o", "Descadastrar", "Cancelar suscripci\u00f3n" })
            {
                replaced = $"REPLACE({replaced}, N'<app_url>/profile\"{Style}{label}', "
                    + $"N'<app_url>/unsubscribe?token=<unsubscribe_token>\"{Style}{label}')";
            }

            migrationBuilder.Sql($"""
                UPDATE [Communication].[NotificationTemplate]
                SET [Body] = {replaced}
                WHERE [Body] LIKE N'%<app_url>/profile%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reverted: the profile link did not unsubscribe.
        }
    }
}
