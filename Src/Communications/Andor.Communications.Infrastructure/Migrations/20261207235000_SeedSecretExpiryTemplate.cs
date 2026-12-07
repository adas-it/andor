using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>Data only: the <c>secret_expiry</c> type, sent by the vault. Placeholder: &lt;items&gt;.</summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207235000_SeedSecretExpiryTemplate")]
    public partial class SeedSecretExpiryTemplate : Migration
    {
        private const string TypeId = "a55e7000-0000-4000-8000-000000000011";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'secret_expiry')
BEGIN
    INSERT INTO [Communication].[NotificationType]
        ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('{TypeId}', 'secret_expiry', N'Secret expiry', 1, 'email', '2026-12-07 23:50:00', '2026-12-07 23:50:00');

    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('a55e7000-0000-4000-8000-000000000012', '{TypeId}', 1, 'br', 'default', N'Segredos perto de expirar',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Validade</h2><p>Estes itens do cofre precisam ser renovados:</p><p><items></p><p style=""font-size:12px;color:#757575"">Troque os valores no portal de administração.</p></div>', 1, '2026-12-07 23:50:00');

    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('a55e7000-0000-4000-8000-000000000013', '{TypeId}', 1, 'en', 'default', N'Secrets about to expire',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Expiry</h2><p>These items of the vault need to be renewed:</p><p><items></p><p style=""font-size:12px;color:#757575"">Change the values in the administration portal.</p></div>', 0, '2026-12-07 23:50:00');

    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('a55e7000-0000-4000-8000-000000000014', '{TypeId}', 1, 'es', 'default', N'Secretos por expirar',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Validez</h2><p>Estos elementos de la bóveda deben renovarse:</p><p><items></p><p style=""font-size:12px;color:#757575"">Cambia los valores en el portal de administración.</p></div>', 0, '2026-12-07 23:50:00');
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
