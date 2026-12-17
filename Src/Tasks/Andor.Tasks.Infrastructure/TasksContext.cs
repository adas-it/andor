using Andor.Tasks.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.Tasks.Infrastructure;

public sealed class TasksContext(DbContextOptions<TasksContext> options) : DbContext(options)
{
    public DbSet<PlanningTask> Tasks => Set<PlanningTask>();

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
            entity.Property(x => x.ExpectedAmount).HasPrecision(18, 2);
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();

            entity.HasIndex(x => new { x.AccountId, x.DoneAt, x.DueDate });
            entity.HasIndex(x => new { x.AccountId, x.AssetId });
            entity.HasIndex(x => new { x.AccountId, x.GoalId });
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
