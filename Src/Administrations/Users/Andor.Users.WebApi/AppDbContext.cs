using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Andor.Users.WebApi;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<ApplicationUser> Users => Set<ApplicationUser>();

    /// <summary>Shared key ring: protects the TOTP secrets and the sign-in cookies across restarts and replicas.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(user =>
        {
            user.Property(u => u.FullName).HasMaxLength(256);
            user.Property(u => u.Email).HasMaxLength(254);
            user.Property(u => u.Description).HasMaxLength(1024);
            user.Property(u => u.SecurityStamp).HasMaxLength(64);
            user.Property(u => u.MfaSecret).HasMaxLength(1024);
            user.Property(u => u.MfaPendingSecret).HasMaxLength(1024);
        });

        builder.UseOpenIddict();
    }
}
