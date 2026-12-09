using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the notices of Larito, the personal assistant: planned movements due in the next days (e-mail) and the
    /// ones it marked as realized (bell + e-mail). A type that already exists is left as it is.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261209173000_SeedPlannedMovementNotices")]
    public partial class SeedPlannedMovementNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'movements-due-soon')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('490551a0-1f5e-535e-af3c-4323cba12ecf', 'movements-due-soon', N'Larito: movements due in the next days', 1, 'email', '2026-12-09 17:30:00', '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('83210dd0-120d-5f9e-85c3-2ce102ac0612', '490551a0-1f5e-535e-af3c-4323cba12ecf', 1, 'br', 'default', N'Larito: movimentos que vencem nos próximos <days> dias',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Larito avisa: <count> movimento(s) vencem nos próximos <days> dias</h2><p>Conta ""<account>"":</p><p><list></p><p style=""color:#616161"">⏰ Não se esqueça de agendar! · 🤖 O Larito marca como realizado sozinho no dia.</p><p><a href=""<app_url>"" style=""color:#009688"">Abrir o Lareo</a></p></div>', 1, '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('46e74a9c-8d3b-55bf-ae45-13a423f1b2fa', '490551a0-1f5e-535e-af3c-4323cba12ecf', 1, 'en', 'default', N'Larito: movements due in the next <days> days',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Larito reminds you: <count> movement(s) due in the next <days> days</h2><p>Account ""<account>"":</p><p><list></p><p style=""color:#616161"">⏰ Do not forget to schedule it! · 🤖 Larito marks it as realized by itself on the day.</p><p><a href=""<app_url>"" style=""color:#009688"">Open Lareo</a></p></div>', 0, '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('ccc05beb-0321-5dc9-9870-17e9a507ae62', '490551a0-1f5e-535e-af3c-4323cba12ecf', 1, 'es', 'default', N'Larito: movimientos que vencen en los próximos <days> días',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Larito te avisa: <count> movimiento(s) vencen en los próximos <days> días</h2><p>Cuenta ""<account>"":</p><p><list></p><p style=""color:#616161"">⏰ ¡No olvides programarlo! · 🤖 Larito lo marca como realizado solo ese día.</p><p><a href=""<app_url>"" style=""color:#009688"">Abrir Lareo</a></p></div>', 0, '2026-12-09 17:30:00');
END");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'movements-auto-realized')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('e9eef48c-9cb8-53a9-814c-7d67d46e6f93', 'movements-auto-realized', N'Larito marked movements as realized', 1, 'email,in_app', '2026-12-09 17:30:00', '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('eba351a5-5a37-505f-9cfc-f70b9805bda8', 'e9eef48c-9cb8-53a9-814c-7d67d46e6f93', 1, 'br', 'default', N'Larito marcou <count> movimento(s) como realizado(s)',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Seu assistente pessoal Larito marcou <count> movimento(s) como realizado(s)</h2><p>Conta ""<account>"":</p><p><list></p><p><a href=""<app_url>"" style=""color:#009688"">Abrir o Lareo</a></p></div>', 1, '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('b8232a2d-4fc0-5fb5-99f6-796725afd493', 'e9eef48c-9cb8-53a9-814c-7d67d46e6f93', 3, 'br', 'default', N'Larito marcou <count> movimento(s) como realizado(s)',
        N'Conta ""<account>"": <list>', 1, '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('41314490-ca20-5634-86c3-a7f98db3e530', 'e9eef48c-9cb8-53a9-814c-7d67d46e6f93', 1, 'en', 'default', N'Larito marked <count> movement(s) as realized',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Your personal assistant Larito marked <count> movement(s) as realized</h2><p>Account ""<account>"":</p><p><list></p><p><a href=""<app_url>"" style=""color:#009688"">Open Lareo</a></p></div>', 0, '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('d4bc7a7b-61bc-5a2a-a512-cb370357d375', 'e9eef48c-9cb8-53a9-814c-7d67d46e6f93', 3, 'en', 'default', N'Larito marked <count> movement(s) as realized',
        N'Account ""<account>"": <list>', 0, '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('1cdf0506-3210-598b-baf2-fc5d18fa5806', 'e9eef48c-9cb8-53a9-814c-7d67d46e6f93', 1, 'es', 'default', N'Larito marcó <count> movimiento(s) como realizado(s)',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Tu asistente personal Larito marcó <count> movimiento(s) como realizado(s)</h2><p>Cuenta ""<account>"":</p><p><list></p><p><a href=""<app_url>"" style=""color:#009688"">Abrir Lareo</a></p></div>', 0, '2026-12-09 17:30:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('d59edbb8-fc5c-5c28-a020-414b596709a8', 'e9eef48c-9cb8-53a9-814c-7d67d46e6f93', 3, 'es', 'default', N'Larito marcó <count> movimiento(s) como realizado(s)',
        N'Cuenta ""<account>"": <list>', 0, '2026-12-09 17:30:00');
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE t FROM [Communication].[NotificationTemplate] t
JOIN [Communication].[NotificationType] n ON n.[Id] = t.[NotificationTypeId]
WHERE n.[Key] IN ('movements-due-soon', 'movements-auto-realized');
DELETE FROM [Communication].[NotificationType] WHERE [Key] IN ('movements-due-soon', 'movements-auto-realized');");
        }
    }
}
