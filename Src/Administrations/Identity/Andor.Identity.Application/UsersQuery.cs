using Andor.Identity.Domain;
using Andor.Identity.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Andor.Identity.Application;

/// <summary>Paged, filtered and sorted user list for the administration portal.</summary>
public sealed class UsersQuery(
    IIdentityDbContext db,
    AccountService accounts,
    IOptions<AccountOptions> options,
    TimeProvider timeProvider)
{
    private const int MaximumPageSize = 100;

    public async Task<UsersListResponse> SearchAsync(UsersListRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pageSize = Math.Clamp(request.PageSize, 1, MaximumPageSize);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var visible = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.GroupId))
            visible = visible.Where(user => user.Group == request.GroupId
                || user.Memberships.Any(membership => membership.Group == request.GroupId));

        var users = visible.Select(user => new Row
        {
            Id = user.Id,
            FullName = user.FullName ?? user.UserName,
            UserName = user.UserName,
            Email = user.Email,
            Group = user.Group,
            Source = user.ExternalKey != null ? "identityProvider" : "local",
            Status = user.LockoutEnd != null && user.LockoutEnd > now
                ? "locked"
                : !user.Enabled
                    ? "disabled"
                    : user.MustChangePassword
                        ? "mustChangePassword"
                        : "active",
            LastSignIn = user.LastSignInAt,
        });

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = $"%{EscapeLike(request.Search.Trim())}%";
            users = users.Where(user =>
                EF.Functions.Like(user.FullName, pattern, "\\")
                || EF.Functions.Like(user.UserName, pattern, "\\")
                || (user.Email != null && EF.Functions.Like(user.Email, pattern, "\\")));
        }

        if (!string.IsNullOrWhiteSpace(request.Source))
        {
            var source = string.Equals(request.Source, "identityProvider", StringComparison.OrdinalIgnoreCase)
                ? "identityProvider"
                : "local";
            users = users.Where(user => user.Source == source);
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
            users = users.Where(user => user.Status == request.Status);

        var totalCount = await users.CountAsync(cancellationToken);
        var page = totalCount == 0 ? 1 : Math.Min(Math.Max(request.Page, 1), (totalCount - 1) / pageSize + 1);
        var active = await users.CountAsync(user => user.Status == "active", cancellationToken);
        var mustChange = await users.CountAsync(user => user.Status == "mustChangePassword", cancellationToken);
        var disabledOrLocked = await users.CountAsync(
            user => user.Status == "disabled" || user.Status == "locked", cancellationToken);

        var items = await Sort(users, request.SortBy, request.Descending)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var groups = await accounts.GetGroupsAsync(cancellationToken);
        var policy = options.Value.PasswordPolicy;

        return new UsersListResponse(
            items.Select(user => new UserListItemResponse(
                user.Id,
                user.FullName,
                user.UserName,
                user.Email,
                user.Source,
                user.Group,
                user.Group,
                user.Status,
                user.LastSignIn is { } lastSignIn ? DateTime.SpecifyKind(lastSignIn, DateTimeKind.Utc) : null)).ToArray(),
            totalCount,
            page,
            pageSize,
            new UsersListSummaryResponse(totalCount, active, mustChange, disabledOrLocked),
            groups.Select(group => new UsersListGroupResponse(group, group)).ToArray(),
            new UsersListPasswordPolicyResponse(policy.MinimumLength, policy.RequireStrongPassword));
    }

    private static IOrderedQueryable<Row> Sort(IQueryable<Row> users, string? sortBy, bool descending)
    {
        var ordered = (sortBy?.ToLowerInvariant(), descending) switch
        {
            ("group", false) => users.OrderBy(user => user.Group),
            ("group", true) => users.OrderByDescending(user => user.Group),
            ("email", false) => users.OrderBy(user => user.Email),
            ("email", true) => users.OrderByDescending(user => user.Email),
            ("status", false) => users.OrderBy(user => user.Status),
            ("status", true) => users.OrderByDescending(user => user.Status),
            ("lastsignin", false) => users.OrderBy(user => user.LastSignIn),
            ("lastsignin", true) => users.OrderByDescending(user => user.LastSignIn),
            ("source", false) => users.OrderBy(user => user.Source).ThenBy(user => user.UserName),
            ("source", true) => users.OrderByDescending(user => user.Source).ThenByDescending(user => user.UserName),
            ("username", false) => users.OrderBy(user => user.UserName),
            ("username", true) => users.OrderByDescending(user => user.UserName),
            ("name", true) => users.OrderByDescending(user => user.FullName),
            _ => users.OrderBy(user => user.FullName),
        };
        return descending ? ordered.ThenByDescending(user => user.Id) : ordered.ThenBy(user => user.Id);
    }

    private static string EscapeLike(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);

    private sealed class Row
    {
        public Guid Id { get; init; }
        public string FullName { get; init; } = null!;
        public string UserName { get; init; } = null!;
        public string? Email { get; init; }
        public string Group { get; init; } = null!;
        public string Source { get; init; } = null!;
        public string Status { get; init; } = null!;
        public DateTime? LastSignIn { get; init; }
    }
}
