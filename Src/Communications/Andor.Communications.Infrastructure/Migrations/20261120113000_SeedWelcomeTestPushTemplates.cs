using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: adds a "test" variant of the <c>welcome</c> notification type (the editor's
    /// "welcome-after-verification") on the Push (2) and In-app (3) channels, in br/en/es.
    /// The variant is never the default and no selection rule points to it, so real users keep
    /// receiving nothing new: it is only used when requested explicitly (RequestedVariant = "test")
    /// or from the portal's "Send a test". Inserts nothing if the welcome type does not exist.
    /// </summary>
    public partial class SeedWelcomeTestPushTemplates : Migration
    {
        private static readonly Guid WelcomeTypeId = new("875725eb-683a-4f33-b27f-32489d127e4b");

        // Id, Channel (2 = push, 3 = in_app), ContentLanguage, Subject, Body
        private static readonly object[][] Templates =
        [
            new object[] { new Guid("7e570001-0000-4000-8000-000000000001"), 2, "br", "Bem-vindo(a), <name>! [teste]", "Template de teste do push de boas-vindas. Se estás a ler isto, o canal está a funcionar." },
            new object[] { new Guid("7e570002-0000-4000-8000-000000000002"), 2, "en", "Welcome, <name>! [test]", "Welcome push test template. If you are reading this, the channel is working." },
            new object[] { new Guid("7e570003-0000-4000-8000-000000000003"), 2, "es", "¡Bienvenido/a, <name>! [prueba]", "Plantilla de prueba del push de bienvenida. Si lees esto, el canal funciona." },
            new object[] { new Guid("7e570004-0000-4000-8000-000000000004"), 3, "br", "Bem-vindo(a), <name>! [teste]", "Template de teste do push de boas-vindas. Se estás a ler isto, o canal está a funcionar." },
            new object[] { new Guid("7e570005-0000-4000-8000-000000000005"), 3, "en", "Welcome, <name>! [test]", "Welcome push test template. If you are reading this, the channel is working." },
            new object[] { new Guid("7e570006-0000-4000-8000-000000000006"), 3, "es", "¡Bienvenido/a, <name>! [prueba]", "Plantilla de prueba del push de bienvenida. Si lees esto, el canal funciona." },
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var t in Templates)
            {
                migrationBuilder.Sql($@"
IF EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Id] = '{WelcomeTypeId}')
   AND NOT EXISTS (SELECT 1 FROM [Communication].[NotificationTemplate] WHERE [Id] = '{t[0]}')
INSERT INTO [Communication].[NotificationTemplate]
    ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
VALUES
    ('{t[0]}', '{WelcomeTypeId}', {t[1]}, '{t[2]}', 'test', N'{t[3]}', N'{t[4]}', 0, '2026-11-20 11:30:00');");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM [Communication].[NotificationTemplate]
WHERE [Id] IN ('7e570001-0000-4000-8000-000000000001', '7e570002-0000-4000-8000-000000000002', '7e570003-0000-4000-8000-000000000003', '7e570004-0000-4000-8000-000000000004', '7e570005-0000-4000-8000-000000000005', '7e570006-0000-4000-8000-000000000006');");
        }
    }
}
