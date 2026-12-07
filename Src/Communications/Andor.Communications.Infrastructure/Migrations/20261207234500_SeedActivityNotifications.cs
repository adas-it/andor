using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the types and templates of the chat, upgrade request, reverted edit, import and trial notices.
    /// A type that already exists (created in the Admin portal) is left as it is.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261207234500_SeedActivityNotifications")]
    public partial class SeedActivityNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'chat.topic_opened')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('b172df59-3589-53d6-b2b1-cfaf2b3ca407', 'chat.topic_opened', N'Chat: question about a movement', 1, 'email,in_app', '2026-12-07 23:45:00', '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('b8ec7767-29cd-5ef4-b72c-eae6579f54a2', 'b172df59-3589-53d6-b2b1-cfaf2b3ca407', 1, 'br', 'default', N'<author> perguntou sobre um movimento seu',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · <author> perguntou sobre um movimento seu</h2><p><author> abriu uma conversa sobre ""<movement>"".</p><p><a href=""<app_url><link>"" style=""color:#009688"">Abrir o Lareo</a></p></div>', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('5e95cdee-003e-544a-9cbd-806e10183080', 'b172df59-3589-53d6-b2b1-cfaf2b3ca407', 1, 'en', 'default', N'<author> asked about one of your movements',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · <author> asked about one of your movements</h2><p><author> started a conversation about ""<movement>"".</p><p><a href=""<app_url><link>"" style=""color:#009688"">Open Lareo</a></p></div>', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('e58eb143-a638-530a-a875-79e57a632af6', 'b172df59-3589-53d6-b2b1-cfaf2b3ca407', 1, 'es', 'default', N'<author> preguntó sobre un movimiento tuyo',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · <author> preguntó sobre un movimiento tuyo</h2><p><author> abrió una conversación sobre ""<movement>"".</p><p><a href=""<app_url><link>"" style=""color:#009688"">Abrir Lareo</a></p></div>', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('4db643a5-7726-5067-9810-2c888a59ae8a', 'b172df59-3589-53d6-b2b1-cfaf2b3ca407', 3, 'br', 'default', N'<author> perguntou sobre um movimento seu',
        N'<author> abriu uma conversa sobre ""<movement>"".', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('eb998759-a643-51dc-8ccc-b8869e985d5f', 'b172df59-3589-53d6-b2b1-cfaf2b3ca407', 3, 'en', 'default', N'<author> asked about one of your movements',
        N'<author> started a conversation about ""<movement>"".', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('bb3cfb6e-8f5c-584e-ac17-0638ac00099d', 'b172df59-3589-53d6-b2b1-cfaf2b3ca407', 3, 'es', 'default', N'<author> preguntó sobre un movimiento tuyo',
        N'<author> abrió una conversación sobre ""<movement>"".', 0, '2026-12-07 23:45:00');
END");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'chat.topic_reply')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('1b20793f-d370-5bed-989f-58322e29e274', 'chat.topic_reply', N'Chat: reply in a topic', 1, 'in_app', '2026-12-07 23:45:00', '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('8443c90e-a266-5b6c-b29f-88e910affaec', '1b20793f-d370-5bed-989f-58322e29e274', 3, 'br', 'default', N'<author> respondeu',
        N'<author> respondeu uma conversa de que você participa.', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('77a8bfdf-0f2d-511d-a9b4-95bb8cd587b5', '1b20793f-d370-5bed-989f-58322e29e274', 3, 'en', 'default', N'<author> replied',
        N'<author> replied in a conversation you are part of.', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('2c6653b4-50a3-54ad-9df6-ea348d7ff1ae', '1b20793f-d370-5bed-989f-58322e29e274', 3, 'es', 'default', N'<author> respondió',
        N'<author> respondió una conversación en la que participas.', 0, '2026-12-07 23:45:00');
END");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'chat.mention')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('bc748a46-ff89-5cf4-bd10-ec6a3a4b6254', 'chat.mention', N'Chat: mention', 1, 'in_app', '2026-12-07 23:45:00', '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('282487b3-c3ba-543e-affb-9db69dbf7d5b', 'bc748a46-ff89-5cf4-bd10-ec6a3a4b6254', 3, 'br', 'default', N'<author> mencionou você',
        N'<author> mencionou você no chat.', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('3ca8088a-7271-5d38-8d36-c3d17cc325ef', 'bc748a46-ff89-5cf4-bd10-ec6a3a4b6254', 3, 'en', 'default', N'<author> mentioned you',
        N'<author> mentioned you in the chat.', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('c414a0bc-24fd-5ad1-bb32-570132bd09b3', 'bc748a46-ff89-5cf4-bd10-ec6a3a4b6254', 3, 'es', 'default', N'<author> te mencionó',
        N'<author> te mencionó en el chat.', 0, '2026-12-07 23:45:00');
END");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'account.upgrade_requested')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('7f7f95ce-7476-5639-8dcd-72feb9781797', 'account.upgrade_requested', N'Upgrade requested by a member', 1, 'email,in_app', '2026-12-07 23:45:00', '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('374a4209-794d-55f8-83ef-6b58410a7c34', '7f7f95ce-7476-5639-8dcd-72feb9781797', 1, 'br', 'default', N'<requester> pediu um plano maior',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · <requester> pediu um plano maior</h2><p><requester> pediu para assinar um plano maior para a conta ""<account>"".</p><p><a href=""<app_url>"" style=""color:#009688"">Abrir o Lareo</a></p></div>', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('e06d3076-2151-5af3-af39-897a6d633890', '7f7f95ce-7476-5639-8dcd-72feb9781797', 1, 'en', 'default', N'<requester> asked for a bigger plan',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · <requester> asked for a bigger plan</h2><p><requester> asked for a bigger plan for the ""<account>"" account.</p><p><a href=""<app_url>"" style=""color:#009688"">Open Lareo</a></p></div>', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('0d2e42ad-0735-5ff0-8d03-aad7b801d936', '7f7f95ce-7476-5639-8dcd-72feb9781797', 1, 'es', 'default', N'<requester> pidió un plan mayor',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · <requester> pidió un plan mayor</h2><p><requester> pidió un plan mayor para la cuenta ""<account>"".</p><p><a href=""<app_url>"" style=""color:#009688"">Abrir Lareo</a></p></div>', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('53a938c7-adfd-53ab-aa38-3c348eb21d8f', '7f7f95ce-7476-5639-8dcd-72feb9781797', 3, 'br', 'default', N'<requester> pediu um plano maior',
        N'<requester> pediu para assinar um plano maior para a conta ""<account>"".', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('b621a172-6cb1-5ef2-a6f5-73c7f5519af1', '7f7f95ce-7476-5639-8dcd-72feb9781797', 3, 'en', 'default', N'<requester> asked for a bigger plan',
        N'<requester> asked for a bigger plan for the ""<account>"" account.', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('b35b69dc-8a34-56f3-8a38-81f900359e39', '7f7f95ce-7476-5639-8dcd-72feb9781797', 3, 'es', 'default', N'<requester> pidió un plan mayor',
        N'<requester> pidió un plan mayor para la cuenta ""<account>"".', 0, '2026-12-07 23:45:00');
END");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'movement-edit-reverted')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('5585e1dc-b2fc-5612-a4d0-ebe1bfc24e0e', 'movement-edit-reverted', N'Your edit was reverted', 1, 'in_app', '2026-12-07 23:45:00', '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('4f80b93c-58f5-59f1-b457-a0d00bb8f17b', '5585e1dc-b2fc-5612-a4d0-ebe1bfc24e0e', 3, 'br', 'default', N'Sua edição foi desfeita',
        N'A sua edição de ""<movement>"" na conta ""<account>"" foi desfeita.', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('fc5463fe-d213-508a-964f-ce338191615b', '5585e1dc-b2fc-5612-a4d0-ebe1bfc24e0e', 3, 'en', 'default', N'Your edit was undone',
        N'Your edit of ""<movement>"" in the ""<account>"" account was undone.', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('312f2abc-a439-5423-b2f1-50f65e6bdc30', '5585e1dc-b2fc-5612-a4d0-ebe1bfc24e0e', 3, 'es', 'default', N'Tu edición fue deshecha',
        N'Tu edición de ""<movement>"" en la cuenta ""<account>"" fue deshecha.', 0, '2026-12-07 23:45:00');
END");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'movements-imported')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('a8ed0091-10a2-5c3a-a3fe-2151cd1562b8', 'movements-imported', N'Movements imported', 1, 'in_app', '2026-12-07 23:45:00', '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('3a415110-e3ad-5dd0-9f4c-c8701ec76305', 'a8ed0091-10a2-5c3a-a3fe-2151cd1562b8', 3, 'br', 'default', N'Movimentos importados',
        N'<count> movimentos foram importados na conta ""<account>"".', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('a4efa91e-2c9d-58f5-9f6d-26b94d0df8f5', 'a8ed0091-10a2-5c3a-a3fe-2151cd1562b8', 3, 'en', 'default', N'Movements imported',
        N'<count> movements were imported into the ""<account>"" account.', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('7a4dc8cc-6039-5d1d-973b-81519dcc88ac', 'a8ed0091-10a2-5c3a-a3fe-2151cd1562b8', 3, 'es', 'default', N'Movimientos importados',
        N'Se importaron <count> movimientos en la cuenta ""<account>"".', 0, '2026-12-07 23:45:00');
END");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'subscription-trial-ending')
BEGIN
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES ('b87da282-827f-5bf5-a5b1-594f056f1765', 'subscription-trial-ending', N'Trial ending', 1, 'email,in_app', '2026-12-07 23:45:00', '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('0c07bc3b-a336-5ea1-966d-e1da097fd7b0', 'b87da282-827f-5bf5-a5b1-594f056f1765', 1, 'br', 'default', N'Seu período de teste está acabando',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Seu período de teste está acabando</h2><p>O período de teste do seu plano termina em <date>.</p><p><a href=""<app_url>"" style=""color:#009688"">Abrir o Lareo</a></p></div>', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('1ad2d63a-468d-5ad9-b45e-e6c0c849ce3f', 'b87da282-827f-5bf5-a5b1-594f056f1765', 1, 'en', 'default', N'Your trial is ending',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Your trial is ending</h2><p>The trial of your plan ends on <date>.</p><p><a href=""<app_url>"" style=""color:#009688"">Open Lareo</a></p></div>', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('877787e2-8f95-59a7-a038-fdfd010dd60e', 'b87da282-827f-5bf5-a5b1-594f056f1765', 1, 'es', 'default', N'Tu periodo de prueba está terminando',
        N'<div style=""font-family:Arial,sans-serif;color:#212121""><h2 style=""color:#009688"">Lareo · Tu periodo de prueba está terminando</h2><p>El periodo de prueba de tu plan termina el <date>.</p><p><a href=""<app_url>"" style=""color:#009688"">Abrir Lareo</a></p></div>', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('e016bd0a-1d25-5b75-a7a0-f3eed077bd7a', 'b87da282-827f-5bf5-a5b1-594f056f1765', 3, 'br', 'default', N'Seu período de teste está acabando',
        N'O período de teste do seu plano termina em <date>.', 1, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('d5e22bb5-9022-52e6-b7a2-487e9bf74da0', 'b87da282-827f-5bf5-a5b1-594f056f1765', 3, 'en', 'default', N'Your trial is ending',
        N'The trial of your plan ends on <date>.', 0, '2026-12-07 23:45:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES ('9f35652a-af85-5702-8169-b0f50f675284', 'b87da282-827f-5bf5-a5b1-594f056f1765', 3, 'es', 'default', N'Tu periodo de prueba está terminando',
        N'El periodo de prueba de tu plan termina el <date>.', 0, '2026-12-07 23:45:00');
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE t FROM [Communication].[NotificationTemplate] t
JOIN [Communication].[NotificationType] n ON n.[Id] = t.[NotificationTypeId]
WHERE n.[Key] IN ('chat.topic_opened', 'chat.topic_reply', 'chat.mention', 'account.upgrade_requested', 'movement-edit-reverted', 'movements-imported', 'subscription-trial-ending');
DELETE FROM [Communication].[NotificationType] WHERE [Key] IN ('chat.topic_opened', 'chat.topic_reply', 'chat.mention', 'account.upgrade_requested', 'movement-edit-reverted', 'movements-imported', 'subscription-trial-ending');");
        }
    }
}
