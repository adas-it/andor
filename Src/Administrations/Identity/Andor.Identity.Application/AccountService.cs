using Andor.Identity.Domain;
using System.Security.Cryptography;
using System.Text;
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
    Forbidden,
}

public sealed record AccountResult(AccountOutcome Outcome, IReadOnlyList<string> Errors)
{
    public static readonly AccountResult Ok = new(AccountOutcome.Ok, []);
    public static readonly AccountResult NotFound = new(AccountOutcome.NotFound, [AccountErrors.UserNotFound]);

    public bool Succeeded => Outcome == AccountOutcome.Ok;

    public static AccountResult Invalid(IReadOnlyList<string> errors) => new(AccountOutcome.Invalid, errors);

    public static AccountResult Conflict(string error) => new(AccountOutcome.Conflict, [error]);
}

public enum InitialPasswordOutcome
{
    Succeeded,

    /// <summary>The account was not provisioned yet (the Service Bus message has not arrived); the client retries.</summary>
    ProvisioningPending,

    /// <summary>Missing, expired or mismatched ticket, or a password that was already set. Deliberately one outcome.</summary>
    InvalidTicket,

    WeakPassword,
}

public sealed record InitialPasswordResult(InitialPasswordOutcome Outcome, IReadOnlyList<string> Errors)
{
    public static readonly InitialPasswordResult Succeeded = new(InitialPasswordOutcome.Succeeded, []);
    public static readonly InitialPasswordResult ProvisioningPending = new(InitialPasswordOutcome.ProvisioningPending, []);
    public static readonly InitialPasswordResult InvalidTicket = new(InitialPasswordOutcome.InvalidTicket, []);
}

/// <summary>Credential checks, lockout, password changes and administrative account state changes.</summary>
public sealed class AccountService(
    IIdentityDbContext db,
    IPasswordHasher<ApplicationUser> hasher,
    IOptions<AccountOptions> options,
    TimeProvider timeProvider,
    IAuditEventPublisher? audit = null)
{
    private static readonly SemaphoreSlim[] FailureGates = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];

    private static readonly ApplicationUser TimingDummy = new() { UserName = "timing-dummy" };
    private static readonly string TimingDummyHash = new PasswordHasher<ApplicationUser>()
        .HashPassword(TimingDummy, Guid.NewGuid().ToString("N"));

    public AccountOptions Options => options.Value;

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public Task<ApplicationUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
        => db.Users.Include(user => user.Memberships).SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<ApplicationUser?> FindByUserNameAsync(string userName, CancellationToken cancellationToken)
        => db.Users.Include(user => user.Memberships).SingleOrDefaultAsync(user => user.UserName == userName.Trim(), cancellationToken);

    /// <summary>
    /// Checks a user name and password, counting failures towards lockout. Disabled and unknown accounts fail
    /// exactly like a wrong password so the response does not reveal which accounts exist.
    /// </summary>
    public async Task<(PasswordCheckStatus Status, ApplicationUser? User)> CheckPasswordAsync(
        string? userName, string? password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return (PasswordCheckStatus.Failed, null);

        var user = await db.Users.Include(u => u.Memberships)
            .SingleOrDefaultAsync(u => u.UserName == userName.Trim(), cancellationToken);
        if (user is null || user.IsExternal || string.IsNullOrEmpty(user.PasswordHash))
        {
            // A self-service account without its first password yet behaves exactly like an unknown one.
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
        var locked = false;

        // Parallel attempts each loaded the same counter: one at a time, from the stored value, so all of them count.
        var gate = FailureGates[(user.Id.GetHashCode() & int.MaxValue) % FailureGates.Length];
        await gate.WaitAsync(cancellationToken);
        try
        {
            await db.Users.Entry(user).ReloadAsync(cancellationToken);
            user.AccessFailedCount++;
            if (user.AccessFailedCount >= Math.Max(1, Options.Lockout.MaxFailedAttempts))
            {
                user.LockoutEnd = UtcNow.AddMinutes(Options.Lockout.DurationMinutes);
                user.AccessFailedCount = 0;
                locked = true;
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }

        await AuditSignInAsync(AuditActions.SignInFailed, AuditOutcomes.Failure, user, cancellationToken);
        if (locked)
            await AuditSignInAsync(AuditActions.AccountLocked, AuditOutcomes.Failure, user, cancellationToken);
    }

    /// <summary>Clears the failure counter once every required factor succeeded.</summary>
    public async Task CompleteSignInAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.LastSignInAt = UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await AuditSignInAsync(AuditActions.SignInSucceeded, AuditOutcomes.Success, user, cancellationToken);
    }

    /// <summary>Only known accounts are audited: failures for unknown names are not stored, so anonymous requests cannot grow the trail.</summary>
    private Task AuditSignInAsync(string action, string outcome, ApplicationUser user, CancellationToken cancellationToken)
        => audit is null
            ? Task.CompletedTask
            : audit.PublishAsync(
                new AuditRecord(
                    AuditCategories.Authentication, action, outcome, user.Id, user.UserName,
                    "user", user.Id.ToString("D"), user.UserName),
                cancellationToken);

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
                || string.IsNullOrEmpty(user.PasswordHash)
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

        if (audit is not null)
            await audit.PublishAsync(
                new AuditRecord(
                    AuditCategories.Account, AuditActions.UserPasswordChanged, AuditOutcomes.Success, user.Id, user.UserName,
                    AuditTargets.User, user.Id.ToString("D"), user.UserName),
                cancellationToken);

        return AccountResult.Ok;
    }

    /// <summary>
    /// Sets the first password of a self-service account, authorized by the one-time ticket Onboarding returned to the
    /// browser when the e-mail was verified. Only the SHA-256 of the ticket is stored here; the comparison is constant
    /// time and every ticket problem yields the same <see cref="InitialPasswordOutcome.InvalidTicket"/>.
    /// </summary>
    public async Task<InitialPasswordResult> SetInitialPasswordAsync(
        Guid userId, string? ticket, string? password, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(userId, cancellationToken);
        if (user is null)
            return InitialPasswordResult.ProvisioningPending;

        if (user.IsExternal
            || !string.IsNullOrEmpty(user.PasswordHash)
            || user.PasswordSetupTicketExpiresAt is not { } expiresAt
            || expiresAt <= UtcNow
            || !PasswordSetupTicket.Matches(ticket, user.PasswordSetupTicketHash))
            return InitialPasswordResult.InvalidTicket;

        var errors = PasswordPolicy.Validate(password, Options.PasswordPolicy);
        if (errors.Count > 0)
            return new InitialPasswordResult(InitialPasswordOutcome.WeakPassword, errors);

        SetPassword(user, password!, mustChangePassword: false);
        user.PasswordSetupTicketHash = null;
        user.PasswordSetupTicketExpiresAt = null;
        await db.SaveChangesAsync(cancellationToken);

        if (audit is not null)
            await audit.PublishAsync(
                new AuditRecord(
                    AuditCategories.Account, AuditActions.UserInitialPasswordSet, AuditOutcomes.Success, user.Id, user.UserName,
                    AuditTargets.User, user.Id.ToString("D"), user.UserName),
                cancellationToken);

        return InitialPasswordResult.Succeeded;
    }

    /// <summary>How long the link of "forgot password" works.</summary>
    public static readonly TimeSpan PasswordResetLifetime = TimeSpan.FromHours(1);

    /// <summary>A second request inside this time sends nothing, so the form cannot flood someone's inbox.</summary>
    public static readonly TimeSpan PasswordResetCooldown = TimeSpan.FromMinutes(2);

    /// <summary>
    /// A one-time reset ticket for the account of this user name or e-mail. Null when there is nothing to send
    /// (unknown, disabled, external or asked a moment ago): the screen answers the same in every case.
    /// </summary>
    public async Task<(ApplicationUser User, string Ticket)?> CreatePasswordResetAsync(
        string? userNameOrEmail, CancellationToken cancellationToken)
    {
        var value = userNameOrEmail?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 256)
            return null;

        var user = await db.Users.SingleOrDefaultAsync(u => u.UserName == value, cancellationToken);
        if (user is null)
        {
            var byEmail = await db.Users.Where(u => u.Email == value).Take(2).ToListAsync(cancellationToken);
            user = byEmail.Count == 1 ? byEmail[0] : null;
        }

        if (user is null || !user.Enabled || user.IsExternal || string.IsNullOrWhiteSpace(user.Email))
            return null;

        if (user.PasswordResetTicketExpiresAt is { } previous && previous - PasswordResetLifetime + PasswordResetCooldown > UtcNow)
            return null;

        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        user.PasswordResetTicketHash = PasswordSetupTicket.Hash(ticket);
        user.PasswordResetTicketExpiresAt = UtcNow + PasswordResetLifetime;
        await db.SaveChangesAsync(cancellationToken);
        await RecordOwnEventAsync(user, AuditActions.UserPasswordResetRequested, cancellationToken);

        return (user, ticket);
    }

    /// <summary>
    /// Sets a new password with the ticket of the e-mail. Ends every session and clears a lockout; a second factor
    /// stays required at the next sign-in.
    /// </summary>
    public async Task<AccountResult> RecoverPasswordAsync(
        Guid userId, string? ticket, string? newPassword, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(userId, cancellationToken);
        if (user is null
            || !user.Enabled
            || user.IsExternal
            || user.PasswordResetTicketExpiresAt is not { } expiresAt
            || expiresAt <= UtcNow
            || !PasswordSetupTicket.Matches(ticket, user.PasswordResetTicketHash))
            return AccountResult.NotFound;

        var errors = ValidateNewPassword(user, newPassword);
        if (errors.Count > 0)
            return AccountResult.Invalid(errors);

        SetPassword(user, newPassword!, mustChangePassword: false);
        user.PasswordResetTicketHash = null;
        user.PasswordResetTicketExpiresAt = null;
        user.PasswordSetupTicketHash = null;
        user.PasswordSetupTicketExpiresAt = null;
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        await db.SaveChangesAsync(cancellationToken);
        await RecordOwnEventAsync(user, AuditActions.UserPasswordRecovered, cancellationToken);

        return AccountResult.Ok;
    }

    private Task RecordOwnEventAsync(ApplicationUser user, string action, CancellationToken cancellationToken)
        => audit is null
            ? Task.CompletedTask
            : audit.PublishAsync(
                new AuditRecord(
                    AuditCategories.Account, action, AuditOutcomes.Success, user.Id, user.UserName,
                    AuditTargets.User, user.Id.ToString("D"), user.UserName),
                cancellationToken);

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
        if (await db.Users.AnyAsync(
                user => administratorGroups.Contains(user.Group)
                    || user.Memberships.Any(membership => administratorGroups.Contains(membership.Group)),
                cancellationToken))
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

        // Every account belongs to Users; any other group is an explicit assignment by the creating administrator.
        _ = user.AddMembership(IdentityGroups.Users, UserGroupSources.System, UtcNow);
        _ = user.AddMembership(group, UserGroupSources.Administrator, UtcNow);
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

    /// <summary>
    /// The person turns off their own sign-in. Nothing is deleted and an administrator can enable it again.
    /// Administrators are refused, so the last one cannot lock everybody out.
    /// </summary>
    public async Task<AccountResult> DeactivateOwnAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(id, cancellationToken);
        if (user is null)
            return AccountResult.NotFound;
        if (Options.IsAdministrator(user))
            return new AccountResult(AccountOutcome.Forbidden, []);

        user.Enabled = false;
        user.SecurityStamp = NewStamp();
        user.PasswordResetTicketHash = null;
        user.PasswordResetTicketExpiresAt = null;
        await db.SaveChangesAsync(cancellationToken);
        await RecordOwnEventAsync(user, AuditActions.UserDisabled, cancellationToken);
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
        var persisted = await db.Groups.AsNoTracking().Select(group => group.Name).ToListAsync(cancellationToken);
        return Options.Groups.Concat(Options.AdministratorGroups).Concat(assigned).Concat(persisted)
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<bool> IsKnownGroupAsync(string group, CancellationToken cancellationToken)
        => (await GetGroupsAsync(cancellationToken)).Contains(group, StringComparer.Ordinal);

    private async Task<bool> IsLastActiveAdministratorAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        if (!Options.IsAdministrator(user))
            return false;

        return !await Administrators.AnyOtherActiveAsync(db, Options, user.Id, cancellationToken);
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

/// <summary>
/// The one-time password setup ticket shared with Onboarding: its hash is the lowercase hex SHA-256 of the UTF-8 bytes of
/// the base64url ticket string.
/// </summary>
public static class PasswordSetupTicket
{
    public static string Hash(string ticket)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ticket)));

    public static bool Matches(string? ticket, string? storedHash)
    {
        if (string.IsNullOrEmpty(ticket) || ticket.Length > 256 || storedHash is not { Length: 64 })
            return false;

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(storedHash);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(ticket)), expected);
    }
}
