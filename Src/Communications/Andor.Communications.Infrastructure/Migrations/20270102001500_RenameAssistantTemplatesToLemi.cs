using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Renames the virtual assistant from "Larito" to "Lemi" in existing notification templates and types.
    /// <para>
    /// Only the assistant name is replaced, in place, so templates edited in the admin portal keep their other changes.
    /// The replacements are case-sensitive (the column collation is not).
    /// </para>
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20270102001500_RenameAssistantTemplatesToLemi")]
    public partial class RenameAssistantTemplatesToLemi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var column in new[] { "Subject", "PreviewText", "Body" })
            {
                migrationBuilder.Sql($"""
                    UPDATE [Communication].[NotificationTemplate]
                    SET [{column}] = REPLACE(REPLACE([{column}] COLLATE Latin1_General_CS_AS,
                            N'LARITO', N'LEMI'),
                            N'Larito', N'Lemi')
                    WHERE [{column}] COLLATE Latin1_General_CS_AS LIKE N'%Larito%'
                       OR [{column}] COLLATE Latin1_General_CS_AS LIKE N'%LARITO%';
                    """);
            }

            foreach (var column in new[] { "Name", "DraftJson" })
            {
                migrationBuilder.Sql($"""
                    UPDATE [Communication].[NotificationType]
                    SET [{column}] = REPLACE(REPLACE([{column}] COLLATE Latin1_General_CS_AS,
                            N'LARITO', N'LEMI'),
                            N'Larito', N'Lemi')
                    WHERE [{column}] COLLATE Latin1_General_CS_AS LIKE N'%Larito%'
                       OR [{column}] COLLATE Latin1_General_CS_AS LIKE N'%LARITO%';
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reverted: "Lemi" may also appear in custom text authored in the admin portal since.
        }
    }
}
