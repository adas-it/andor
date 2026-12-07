using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the <c>password_reset</c> type, the e-mail of "forgot password".
    /// Placeholders: &lt;name&gt;, &lt;link&gt;.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207230000_SeedPasswordResetTemplate")]
    public partial class SeedPasswordResetTemplate : Migration
    {
        private const string TypeId = "a55e7000-0000-4000-8000-000000000001";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'password_reset')
BEGIN
    INSERT INTO [Communication].[NotificationType]
        ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('{TypeId}', 'password_reset', N'Password reset', 1, 'email', '2026-12-07 23:00:00', '2026-12-07 23:00:00');

    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('a55e7000-0000-4000-8000-000000000002', '{TypeId}', 1, 'br', 'default', N'Crie uma nova senha',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Nova senha</h2><p>Olá <name>,</p><p>Recebemos um pedido para trocar sua senha. O link vale por uma hora.</p><p><a href=""<link>"" style=""background:#009688;color:#fff;padding:10px 20px;border-radius:6px;text-decoration:none"">Criar nova senha</a></p><p style=""font-size:12px;color:#757575"">Se não foi você, ignore este e-mail: sua senha continua a mesma.</p></div>', 1, '2026-12-07 23:00:00');

    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('a55e7000-0000-4000-8000-000000000003', '{TypeId}', 1, 'en', 'default', N'Choose a new password',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · New password</h2><p>Hello <name>,</p><p>We received a request to change your password. The link works for one hour.</p><p><a href=""<link>"" style=""background:#009688;color:#fff;padding:10px 20px;border-radius:6px;text-decoration:none"">Choose a new password</a></p><p style=""font-size:12px;color:#757575"">If it was not you, ignore this e-mail: your password stays the same.</p></div>', 0, '2026-12-07 23:00:00');

    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('a55e7000-0000-4000-8000-000000000004', '{TypeId}', 1, 'es', 'default', N'Crea una nueva contraseña',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Nueva contraseña</h2><p>Hola <name>,</p><p>Recibimos una solicitud para cambiar tu contraseña. El enlace vale una hora.</p><p><a href=""<link>"" style=""background:#009688;color:#fff;padding:10px 20px;border-radius:6px;text-decoration:none"">Crear nueva contraseña</a></p><p style=""font-size:12px;color:#757575"">Si no fuiste tú, ignora este correo: tu contraseña no cambia.</p></div>', 0, '2026-12-07 23:00:00');
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
DELETE FROM [Communication].[NotificationTemplate] WHERE [NotificationTypeId] = '{TypeId}';
DELETE FROM [Communication].[NotificationType] WHERE [Id] = '{TypeId}';");
        }
    }
}
