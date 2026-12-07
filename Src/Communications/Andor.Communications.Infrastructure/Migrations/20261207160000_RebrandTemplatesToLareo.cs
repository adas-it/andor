using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// The e-mail templates seeded with the placeholder brand "Berry" now say "Lareo", and the footer's placeholder
    /// company and address ("Berry Finanças Ltda. · Rua Exemplo, 123 · São Paulo/SP · 01000-000") become
    /// "Lareo · 3720-000 Oliveira de Azeméis · Aveiro, Portugal".
    /// <para>
    /// Only those texts are replaced, in place, so templates edited in the admin portal keep their other changes. The
    /// replacements are case-sensitive (the column collation is not): the links to berry.finance are left as they are.
    /// </para>
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207160000_RebrandTemplatesToLareo")]
    public partial class RebrandTemplatesToLareo : Migration
    {
        internal const string OldFooter = "Berry Finanças Ltda. &middot; Rua Exemplo, 123 &middot; São Paulo/SP &middot; 01000-000";
        internal const string NewFooter = "Lareo &middot; 3720-000 Oliveira de Azeméis &middot; Aveiro, Portugal";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The footer first (it contains "Berry"), then the brand in capitals (header) and as a word.
            foreach (var column in new[] { "Subject", "PreviewText", "Body" })
            {
                migrationBuilder.Sql($"""
                    UPDATE [Communication].[NotificationTemplate]
                    SET [{column}] = REPLACE(REPLACE(REPLACE([{column}] COLLATE Latin1_General_CS_AS,
                            N'{OldFooter}', N'{NewFooter}'),
                            N'BERRY', N'LAREO'),
                            N'Berry', N'Lareo')
                    WHERE [{column}] COLLATE Latin1_General_CS_AS LIKE N'%Berry%'
                       OR [{column}] COLLATE Latin1_General_CS_AS LIKE N'%BERRY%';
                    """);
            }

            // Unpublished drafts of the admin portal (JSON): the brand only, since the footer may be JSON-escaped there.
            migrationBuilder.Sql("""
                UPDATE [Communication].[NotificationType]
                SET [DraftJson] = REPLACE(REPLACE([DraftJson] COLLATE Latin1_General_CS_AS,
                        N'BERRY', N'LAREO'),
                        N'Berry', N'Lareo')
                WHERE [DraftJson] COLLATE Latin1_General_CS_AS LIKE N'%Berry%'
                   OR [DraftJson] COLLATE Latin1_General_CS_AS LIKE N'%BERRY%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reverted: "Lareo" may also be text written in the admin portal since, which a blind replace would
            // turn into "Berry".
        }
    }
}
