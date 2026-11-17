using Andor.Identity.Domain;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Andor.Identity.Application;

public enum PasswordCheckStatus
{
    Succeeded,
    Failed,
    LockedOut,
}

public enum AccountOutcome
{
    Ok,
    Invalid,
    NotFound,
    Conflict,
}

public sealed record AccountResult(AccountOutcome Outcome, IReadOnlyList<string> Errors)
{
    public static readonly AccountResult Ok = new(AccountOutcome.Ok, []);
    public static readonly AccountResult NotFound = new(AccountOutcome.NotFound, [AccountErrors.UserNotFound]);

    public bool Succeeded => Outcome == AccountOutcome.Ok;

    public static AccountResult Invalid(IReadOnlyList<string> errors) => new(AccountOutcome.Invalid, errors);

    public static AccountResult Conflict(string error) => new(AccountOutcome.Conflict, [error]);
}

/// <summary>Credential checks, lockout, password changes and administrative account state changes.</summary>
public sealed class AccountService(
    IIdentityDbContext db,
    IPasswordHasher<ApplicationUser> hasher,
    IOptions<AccountOptions> options,
    TimeProvider timeProvider)
{
    private static readonly ApplicationUser TimingDummy = new() { UserName = "timing-dummy" };
    private static readonly string TimingDummyHash = new PasswordHasher<ApplicationUser>()
        .HashPassword(TimingDummy, Guid.NewGuid().ToString("N"));

    public AccountOptions Options => options.Value;

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public Task<ApplicationUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
        => db.Users.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    /// <summary>
    /// Checks a user name and password, counting failures towards lockout. Disabled and unknown accounts fail
    /// exactly like a wrong password so the response does not reveal which accounts exist.
    /// </summary>
    public async Task<(PasswordCheckStatus Status, ApplicationUser? User)> CheckPasswordAsync(
        string? userName, string? password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return (PasswordCheckStatus.Failed, null);

        var user = await db.Users.SingleOrDefaultAsync(u => u.UserName == userName.Trim(), cancellationToken);
        if (user is null || user.IsExternal)
        {
            hasher.VerifyHashedPassword(TimingDummy, TimingDummyHash, password);
            return (PasswordCheckStatus.Failed, null);
        }

        if (user.IsLockedOut(UtcNow))
            return (PasswordCheckStatus.LockedOut, user);

        var verification = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            await RecordFailureAsync(user, cancellationToken);
            return (user.IsLockedOut(UtcNow) ? PasswordCheckStatus.LockedOut : PasswordCheckStatus.Failed, user);
        }

        if (!user.Enabled)
            return (PasswordCheckStatus.Failed, user);

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, password);
            await db.SaveChangesAsync(cancellationToken);
        }

        return (PasswordCheckStatus.Succeeded, user);
    }

    public async Task RecordFailureAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.AccessFailedCount++;
        if (user.AccessFailedCount >= Math.Max(1, Options.Lockout.MaxFailedAttempts))
        {
            user.LockoutEnd = UtcNow.AddMinutes(Options.Lockout.DurationMinutes);
            user.AccessFailedCount = 0;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Clears the failure counter once every required factor succeeded.</summary>
    public async Task CompleteSignInAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.LastSignInAt = UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    /// <summary>Changes the signed-in user's own password. <paramref name="currentPassword"/> is skipped for forced changes.</summary>
    public async Task<AccountResult> ChangeOwnPasswordAsync(
        ApplicationUser user, string? currentPassword, string? newPassword, bool forced, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.IsLockedOut(UtcNow))
            return AccountResult.Conflict(AccountErrors.AccountLocked);

        if (!forced
            && (string.IsNullOrEmpty(currentPassword)
                || hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == PasswordVerificationResult.Failed))
        {
            await RecordFailureAsync(user, cancellationToken);
            return AccountResult.Invalid(user.IsLockedOut(UtcNow)
                ? [AccountErrors.AccountLocked]
                : [AccountErrors.CurrentPasswordIncorrect]);
        }

        var errors = ValidateNewPassword(user, newPassword);
        if (errors.Count > 0)
            return AccountResult.Invalid(errors);

        SetPassword(user, newPassword!, mustChangePassword: false);
        await db.SaveChangesAsync(cancellationToken);
        return AccountResult.Ok;
    }

    public IReadOnlyList<string> ValidateNewPassword(ApplicationUser user, string? newPassword)
    {
        var errors = PasswordPolicy.Validate(newPassword, Options.PasswordPolicy);
        if (errors.Count > 0)
            return errors;

        return IsReused(user, newPassword!) ? [AccountErrors.PasswordReused] : [];
    }

    public Task<(AccountResult Result, ApplicationUser? User)> CreateUserAsync(
        string fullName, string userName, string email, string? description, string group, string password,
        bool enabled, bool mustChangePassword, CancellationToken cancellationToken)
        => CreateUserCoreAsync(
            fullName, userName, email, description, group, password, enabled, mustChangePassword,
            enforcePasswordPolicy: true, cancellationToken);

    /// <summary>
    /// Creates the first administrator when no member of an administrator group exists; returns a null user otherwise.
    /// The password policy is skipped only here so the well-known default (<see cref="BootstrapAdministrator.DefaultPassword"/>)
    /// works out of the box; the account must change it at first sign-in, where the policy is enforced, and administrator
    /// groups require MFA enrollment.
    /// </summary>
    public async Task<(AccountResult Result, ApplicationUser? User)> EnsureBootstrapAdministratorAsync(
        BootstrapAdministrator? settings, CancellationToken cancellationToken)
    {
        var administratorGroups = Options.AdministratorGroups;
        if (await db.Users.AnyAsync(user => administratorGroups.Contains(user.Group), cancellationToken))
            return (AccountResult.Ok, null);

        settings ??= new BootstrapAdministrator();
        var userName = string.IsNullOrWhiteSpace(settings.UserName) ? BootstrapAdministrator.DefaultUserName : settings.UserName;
        return await CreateUserCoreAsync(
            string.IsNullOrWhiteSpace(settings.FullName) ? "Administrator" : settings.FullName,
            userName,
            string.IsNullOrWhiteSpace(settings.Email) ? $"{userName.Trim()}@localhost" : settings.Email,
            "Bootstrap administrator",
            string.IsNullOrWhiteSpace(settings.Group) ? administratorGroups[0] : settings.Group,
            string.IsNullOrEmpty(settings.Password) ? BootstrapAdministrator.DefaultPassword : settings.Password,
            enabled: true,
            mustChangePassword: true,
            enforcePasswordPolicy: false,
            cancellationToken);
    }

    private async Task<(AccountResult Result, ApplicationUser? User)> CreateUserCoreAsync(
        string fullName, string userName, string email, string? description, string group, string password,
        bool enabled, bool mustChangePassword, bool enforcePasswordPolicy, CancellationToken cancellationToken)
    {
        userName = userName.Trim();
        if (!await IsKnownGroupAsync(group, cancellationToken))
            return (new AccountResult(AccountOutcome.NotFound, [AccountErrors.InvalidGroup]), null);

        IReadOnlyList<string> errors = enforcePasswordPolicy ? PasswordPolicy.Validate(password, Options.PasswordPolicy) : [];
        if (errors.Count > 0)
            return (AccountResult.Invalid(errors), null);

        if (await db.Users.AnyAsync(user => user.UserName == userName, cancellationToken))
            return (AccountResult.Conflict(AccountErrors.UserNameTaken), null);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            FullName = fullName.Trim(),
            Email = email.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Group = group,
            Enabled = enabled,
            CreatedAt = UtcNow,
        };
        SetPassword(user, password, mustChangePassword);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return (AccountResult.Ok, user);
    }

    public async Task<AccountResult> ResetPasswordAsync(
        Guid id, string? password, bool mustChangePassword, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(id, cancellationToken);
        if (user is null)
            return AccountResult.NotFound;
        if (user.IsExternal)
            return AccountResult.Conflict(AccountErrors.ExternalAccount);

        var errors = ValidateNewPassword(user, password);
        if (errors.Count > 0)
            return AccountResult.Invalid(errors);

        SetPassword(user, password!, mustChangePassword);
        await db.SaveChangesAsync(cancellationToken);
        return AccountResult.Ok;
    }

    public async Task<AccountResult> DisableAsync(Guid id, Guid actorId, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(id, cancellationToken);
        if (user is null)
            return AccountResult.NotFound;
        if (user.Id == actorId)
            return AccountResult.Conflict(AccountErrors.CannotDisableSelf);
        if (!user.Enabled)
            return AccountResult.Ok;
        if (await IsLastActiveAdministratorAsync(user, cancellationToken))
            return AccountResult.Conflict(AccountErrors.LastActiveAdministrator);

        user.Enabled = false;
        user.SecurityStamp = NewStamp();
        await db.SaveChangesAsync(cancellationToken);
        return AccountResult.Ok;
    }

    public Task<AccountResult> EnableAsync(Guid id, CancellationToken cancellationToken)
        => UpdateAsync(id, user => user.Enabled = true, cancellationToken);

    public Task<AccountResult> UnlockAsync(Guid id, CancellationToken cancellationToken)
        => UpdateAsync(id, user =>
        {
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
        }, cancellationToken);

    /// <summary>Clears lost TOTP credentials; the user changes the password and enrolls again at the next sign-in.</summary>
    public async Task<AccountResult> ResetMfaAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(id, cancellationToken);
        if (user is null)
            return AccountResult.NotFound;
        if (user.IsExternal)
            return AccountResult.Conflict(AccountErrors.ExternalAccount);

        TotpMfaService.Reset(user);
        user.MustChangePassword = true;
        user.SecurityStamp = NewStamp();
        await db.SaveChangesAsync(cancellationToken);
        return AccountResult.Ok;
    }

    /// <summary>Known groups: the configured ones plus any group already assigned to a user.</summary>
    public async Task<IReadOnlyList<string>> GetGroupsAsync(CancellationToken cancellationToken)
    {
        var assigned = await db.Users.AsNoTracking().Select(user => user.Group).Distinct().ToListAsync(cancellationToken);
        return Options.Groups.Concat(Options.AdministratorGroups).Concat(assigned)
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<bool> IsKnownGroupAsync(string group, CancellationToken cancellationToken)
        => (await GetGroupsAsync(cancellationToken)).Contains(group, StringComparer.Ordinal);

    private async Task<bool> IsLastActiveAdministratorAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        if (!Options.IsAdministratorGroup(user.Group))
            return false;

        var administratorGroups = Options.AdministratorGroups;
        return !await db.Users.AnyAsync(
            other => other.Id != user.Id && other.Enabled && administratorGroups.Contains(other.Group),
            cancellationToken);
    }

    private async Task<AccountResult> UpdateAsync(
        Guid id, Action<ApplicationUser> update, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(id, cancellationToken);
        if (user is null)
            return AccountResult.NotFound;

        update(user);
        await db.SaveChangesAsync(cancellationToken);
        return AccountResult.Ok;
    }

    private void SetPassword(ApplicationUser user, string password, bool mustChangePassword)
    {
        var historySize = Math.Max(0, Options.PasswordPolicy.HistorySize);
        if (historySize > 0 && !string.IsNullOrEmpty(user.PasswordHash))
        {
            var history = ReadHistory(user);
            history.Insert(0, user.PasswordHash);
            user.PasswordHistoryJson = JsonSerializer.Serialize(history.Take(historySize).ToArray());
        }

        user.PasswordHash = hasher.HashPassword(user, password);
        user.PasswordChangedAt = UtcNow;
        user.MustChangePassword = mustChangePassword;
        user.SecurityStamp = NewStamp();
    }

    private bool IsReused(ApplicationUser user, string password)
    {
        if (Options.PasswordPolicy.HistorySize <= 0 || string.IsNullOrEmpty(user.PasswordHash))
            return false;

        return ReadHistory(user)
            .Take(Options.PasswordPolicy.HistorySize - 1)
            .Prepend(user.PasswordHash)
            .Any(hash => hasher.VerifyHashedPassword(user, hash, password) != PasswordVerificationResult.Failed);
    }

    private static List<string> ReadHistory(ApplicationUser user)
        => string.IsNullOrEmpty(user.PasswordHistoryJson)
            ? []
            : JsonSerializer.Deserialize<List<string>>(user.PasswordHistoryJson) ?? [];

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
