using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// The e-mail templates carrying the previous brand "Lareo" now say "Lemven".
    /// <para>
    /// Only the brand word is replaced, in place, so templates edited in the admin portal keep their other changes.
    /// The replacements are case-sensitive (the column collation is not).
    /// </para>
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20270101185000_RebrandTemplatesToLemven")]
    public partial class RebrandTemplatesToLemven : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var column in new[] { "Subject", "PreviewText", "Body" })
            {
                migrationBuilder.Sql($"""
                    UPDATE [Communication].[NotificationTemplate]
                    SET [{column}] = REPLACE(REPLACE([{column}] COLLATE Latin1_General_CS_AS,
                            N'LAREO', N'LEMVEN'),
                            N'Lareo', N'Lemven')
                    WHERE [{column}] COLLATE Latin1_General_CS_AS LIKE N'%Lareo%'
                       OR [{column}] COLLATE Latin1_General_CS_AS LIKE N'%LAREO%';
                    """);
            }

            // Unpublished drafts of the admin portal (JSON).
            migrationBuilder.Sql("""
                UPDATE [Communication].[NotificationType]
                SET [DraftJson] = REPLACE(REPLACE([DraftJson] COLLATE Latin1_General_CS_AS,
                        N'LAREO', N'LEMVEN'),
                        N'Lareo', N'Lemven')
                WHERE [DraftJson] COLLATE Latin1_General_CS_AS LIKE N'%Lareo%'
                   OR [DraftJson] COLLATE Latin1_General_CS_AS LIKE N'%LAREO%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reverted: "Lemven" may also be text written in the admin portal since, which a blind replace would
            // turn back into "Lareo".
        }
    }
}
