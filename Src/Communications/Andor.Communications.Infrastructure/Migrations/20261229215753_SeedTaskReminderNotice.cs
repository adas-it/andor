using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// Data only: the reminder of a task (push + bell), whose text the person wrote or is the task's title. A type that
    /// already exists is left as it is.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261229215753_SeedTaskReminderNotice")]
    public partial class SeedTaskReminderNotice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Communication].[NotificationType] WHERE [Key] = 'task-reminder')
BEGIN
    DECLARE @type uniqueidentifier = 'abd4194f-f688-5cf4-b868-fbe69305c8d6';
    INSERT INTO [Communication].[NotificationType] ([Id], [Key], [Name], [Category], [EnabledChannels], [CreatedAt], [UpdatedAt])
    VALUES (@type, 'task-reminder', N'Reminder of a task', 1, 'push,in_app', '2026-12-29 22:00:00', '2026-12-29 22:00:00');
    INSERT INTO [Communication].[NotificationTemplate]
        ([Id], [NotificationTypeId], [Channel], [ContentLanguage], [Variant], [Subject], [Body], [IsDefault], [CreatedAt])
    VALUES
        ('72935845-e058-5b1e-be67-e1370d2aa12c', @type, 2, 'br', 'default', N'Lembrete', N'<text>', 1, '2026-12-29 22:00:00'),
        ('ef648e71-20f6-533f-a658-b5485574859a', @type, 3, 'br', 'default', N'Lembrete', N'<text>', 1, '2026-12-29 22:00:00'),
        ('7606836c-7384-59e2-80c1-0e08582c0cf0', @type, 2, 'en', 'default', N'Reminder', N'<text>', 0, '2026-12-29 22:00:00'),
        ('cd1d32bf-669b-5b5b-90eb-72f5d5222855', @type, 3, 'en', 'default', N'Reminder', N'<text>', 0, '2026-12-29 22:00:00'),
        ('7b18b89d-4d37-5cdc-bac3-0286dc1cdb86', @type, 2, 'es', 'default', N'Recordatorio', N'<text>', 0, '2026-12-29 22:00:00'),
        ('ac346891-87c9-561a-aec0-abb5ae7a6e17', @type, 3, 'es', 'default', N'Recordatorio', N'<text>', 0, '2026-12-29 22:00:00');
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE t FROM [Communication].[NotificationTemplate] t
JOIN [Communication].[NotificationType] n ON n.[Id] = t.[NotificationTypeId]
WHERE n.[Key] = 'task-reminder';
DELETE FROM [Communication].[NotificationType] WHERE [Key] = 'task-reminder';");
        }
    }
}
