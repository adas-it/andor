using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Andor.Identity.Tests;

public sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

public static class AccountFixture
{
    public const string StrongPassword = "Str0ng-Passw0rd!";

    public static ManualTimeProvider Clock() => new(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero));

    public static AppDbContext Database()
        => new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options);

    public static AccountOptions Options(Action<AccountOptions>? configure = null)
    {
        var options = new AccountOptions();
        configure?.Invoke(options);
        return options;
    }

    public static AccountService Service(AppDbContext db, TimeProvider clock, AccountOptions? options = null, AuditTrail? audit = null)
        => new(db, new PasswordHasher<ApplicationUser>(), Microsoft.Extensions.Options.Options.Create(options ?? Options()), clock, audit);

    public static UserGroupService Groups(AppDbContext db, TimeProvider clock, AccountOptions? options = null, AuditTrail? audit = null)
        => new(db, Microsoft.Extensions.Options.Options.Create(options ?? Options()), clock, audit);

    public static AuditTrail Audit(AppDbContext db, TimeProvider clock) => new(db, clock);

    /// <summary>A database with the Admin/Users groups seeded, like the startup of the service.</summary>
    public static async Task<AppDbContext> SeededDatabaseAsync(TimeProvider clock)
    {
        var db = Database();
        await Groups(db, clock).SeedAsync(CancellationToken.None);
        return db;
    }

    public static TotpMfaService Totp(TimeProvider clock) => new(new EphemeralDataProtectionProvider(), clock);

    public static async Task<ApplicationUser> CreateAsync(
        AccountService service, string userName, string group = IdentityGroups.Users, string password = StrongPassword)
    {
        var (result, user) = await service.CreateUserAsync(
            userName, userName, $"{userName}@example.test", null, group, password,
            enabled: true, mustChangePassword: false, CancellationToken.None);
        result.Succeeded.Should().BeTrue(string.Join(",", result.Errors));
        return user!;
    }
}
