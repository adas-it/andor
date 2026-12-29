using Andor.Tasks.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.Tasks.Infrastructure;

public sealed class TasksContext(DbContextOptions<TasksContext> options) : DbContext(options)
{
    public DbSet<PlanningTask> Tasks => Set<PlanningTask>();
    public DbSet<PlanReservation> Reservations => Set<PlanReservation>();
    public DbSet<PlanTemplate> Templates => Set<PlanTemplate>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<PlanningTask>(entity =>
        {
            entity.ToTable("PlanningTasks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Note).HasMaxLength(1000);
            entity.Property(x => x.UnitAmount).HasPrecision(18, 2);
            entity.Property(x => x.Quantity).HasPrecision(9, 2).HasDefaultValue(1m);
            entity.Property(x => x.ExpectedAmount).HasPrecision(18, 2);
            entity.Property(x => x.Repeat).HasConversion<int>().HasDefaultValue(TaskRepeat.None);
            entity.Property(x => x.PaidAmount).HasPrecision(18, 2);
            entity.Property(x => x.PaidFromReserve).HasPrecision(18, 2).HasDefaultValue(0m);
            entity.Property(x => x.LinkedExistingMovement).HasDefaultValue(false);
            entity.Property(x => x.ReminderTimeZone).HasMaxLength(TaskReminder.TimeZoneMaxLength);
            entity.Property(x => x.ReminderText).HasMaxLength(TaskReminder.TextMaxLength);
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();

            entity.HasIndex(x => new { x.AccountId, x.DoneAt, x.DueDate });
            entity.HasIndex(x => new { x.AccountId, x.AssetId });
            entity.HasIndex(x => new { x.AccountId, x.GoalId });
            entity.HasIndex(x => new { x.AccountId, x.ExpectedMovementId });
            entity.HasIndex(x => new { x.AccountId, x.PreviousTaskId });
            entity.HasIndex(x => x.RemindAtUtc).HasFilter("[RemindAtUtc] IS NOT NULL AND [DoneAt] IS NULL");
        });

        modelBuilder.Entity<PlanReservation>(entity =>
        {
            entity.ToTable("PlanReservations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.SubjectType).HasConversion<int>().IsRequired();
            entity.Property(x => x.SubjectId).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(x => x.Date).IsRequired();
            entity.Property(x => x.UserId).IsRequired();
            entity.Property(x => x.CreatedAt).IsRequired();

            entity.HasIndex(x => new { x.AccountId, x.SubjectType, x.SubjectId });
        });

        modelBuilder.Entity<PlanTemplate>(entity =>
        {
            entity.ToTable("PlanTemplates");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Kind).HasConversion<int>().IsRequired();
            entity.Property(x => x.TemplateKey).HasMaxLength(30).IsRequired();
            entity.Property(x => x.Color).HasMaxLength(16).IsRequired();
            entity.Property(x => x.TasksJson).IsRequired();
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();

            entity.HasIndex(x => new { x.AccountId, x.Kind });
        });
    }
}

public sealed class TasksContextFactory : IDesignTimeDbContextFactory<TasksContext>
{
    public TasksContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<TasksContext>();
        optionsBuilder.UseSqlServer("Server=localhost;Database=TasksDesign;Trusted_Connection=True;TrustServerCertificate=True");
        return new TasksContext(optionsBuilder.Options);
    }
}
