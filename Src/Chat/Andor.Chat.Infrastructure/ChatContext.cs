using Andor.Chat.Domain;
using Andor.Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.Chat.Infrastructure;

public class ChatContextFactory : IDesignTimeDbContextFactory<ChatContext>
{
    public ChatContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ChatContext>();
        optionsBuilder.UseSqlServer("Server=.;Database=andor_chat;Trusted_Connection=True;");
        return new ChatContext(optionsBuilder.Options);
    }
}

/// <summary>Own schema "Chat" (ADR-0005). Only ids of Accounts' data are stored, never names or amounts.</summary>
public class ChatContext(DbContextOptions<ChatContext> options)
    : PrincipalContext(options)
{
    public const string Schema = "Chat";

    protected override string OutboxSchema => "ChatOutbox";

    public DbSet<ChatTopic> Topics => Set<ChatTopic>();

    public DbSet<ChatMessage> Messages => Set<ChatMessage>();

    public DbSet<ChatReadState> ReadStates => Set<ChatReadState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ChatTopic>(entity =>
        {
            entity.ToTable("Topics", Schema);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Status).HasConversion<int>();
            entity.Property(x => x.SubjectType).HasConversion<int>().HasDefaultValue(ChatSubjectType.Movement);
            entity.Property(x => x.SubjectName).HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Chat.Topics.SubjectName"));
            entity.HasIndex(x => new { x.AccountId, x.MovementId, x.Status });
            entity.HasIndex(x => new { x.AccountId, x.LastMessageAt });
            entity.HasIndex(x => new { x.AccountId, x.SubjectType, x.SubjectId })
                .IsUnique()
                .HasFilter("[SubjectType] IN (2, 3)");
        });

        modelBuilder.Entity<ChatMessage>(entity =>
        {
            entity.ToTable("Messages", Schema);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Kind).HasConversion<int>();
            entity.Property(x => x.Text).HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Chat.Messages.Text"));
            entity.Property(x => x.SystemPayload).HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Chat.Messages.SystemPayload"));
            entity.HasIndex(x => new { x.AccountId, x.TopicId, x.CreatedAt });
            entity.HasIndex(x => new { x.AccountId, x.OpenedTopicId });
            entity.HasIndex(x => new { x.AccountId, x.MovementId, x.Kind, x.CreatedAt });
        });

        modelBuilder.Entity<ChatReadState>(entity =>
        {
            entity.ToTable("ReadStates", Schema);
            entity.HasKey(x => new { x.UserId, x.AccountId, x.TopicId });
        });
    }
}
