using System.Security.Claims;
using Andor.Accounts.Domain.Members;
using Andor.Authorizations.Domain;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Net.Http.Headers;

namespace Andor.Accounts.Service;

/// <summary>
/// Self-heals <see cref="MemberProfile"/> of the caller. Members that existed before the profile table were seeded as
/// "Membro" and never get a <c>UserCreatedDomainEvent</c>, so on their next request the name is read from the Users
/// module (with the caller's own token) or, failing that, from the token's <c>name</c> claim. Only a missing or
/// "Membro" profile is written. Checked once per user per hour; never fails the request.
/// </summary>
public sealed class MemberProfileFromTokenMiddleware(RequestDelegate next, IMemoryCache cache,
    ILogger<MemberProfileFromTokenMiddleware> logger)
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(1);

    public async Task InvokeAsync(HttpContext context, ICurrentUserService currentUser)
    {
        var user = currentUser.GetCurrentUser();
        if (user.IsAuthenticated && user.UserId != Guid.Empty)
        {
            var cacheKey = $"member-profile-checked:{user.UserId:N}";
            if (!cache.TryGetValue(cacheKey, out _))
            {
                _ = cache.Set(cacheKey, true, CheckEvery);
                await HealAsync(context, user.UserId, context.RequestAborted);
            }
        }

        await next(context);
    }

    private async Task HealAsync(HttpContext context, Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            var profiles = context.RequestServices.GetRequiredService<IMemberProfileRepository>();
            // The login e-mail, so an invite to a member's own address can be refused.
            var email = context.User.FindFirst("email")?.Value ?? context.User.FindFirst(ClaimTypes.Email)?.Value;
            if (!string.IsNullOrWhiteSpace(email))
            {
                await profiles.SetEmailAsync(userId, email, cancellationToken);
            }

            var existing = await profiles.GetManyAsync([userId], cancellationToken);
            if (existing.TryGetValue(userId, out var profile) && profile.Name != MemberProfile.Unknown)
            {
                return;
            }

            var (firstName, lastName) = await FromUsersAsync(context, userId, cancellationToken)
                                        ?? (NameOf(context.User), null);
            if (string.IsNullOrWhiteSpace($"{firstName}{lastName}"))
            {
                logger.LogInformation("No name found for member {UserId}; the profile stays \"{Unknown}\".", userId,
                    MemberProfile.Unknown);
                return;
            }

            await profiles.UpsertAsync(userId, firstName, lastName, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A concurrent first request may insert the same row; the next check fixes anything left behind.
            logger.LogWarning(exception, "Could not fill the member profile of {UserId}.", userId);
        }
    }

    private static async Task<(string? FirstName, string? LastName)?> FromUsersAsync(HttpContext context, Guid userId,
        CancellationToken cancellationToken)
    {
        var header = context.Request.Headers[HeaderNames.Authorization].ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var users = context.RequestServices.GetRequiredService<UsersDirectory>();
        var name = await users.OwnNameAsync(userId, header["Bearer ".Length..].Trim(), cancellationToken);
        return name is { } n && !string.IsNullOrWhiteSpace($"{n.FirstName}{n.LastName}") ? n : null;
    }

    /// <summary>
    /// The token's display name. Identity falls back to the user name when there is no full name; that value
    /// (often the e-mail) is not shown as a member name.
    /// </summary>
    private static string? NameOf(ClaimsPrincipal principal)
    {
        var name = (principal.FindFirst("name")?.Value ?? principal.FindFirst(ClaimTypes.Name)?.Value)?.Trim();
        if (string.IsNullOrEmpty(name) || name.Contains('@'))
        {
            return null;
        }

        var userName = principal.FindFirst("preferred_username")?.Value;
        return string.Equals(name, userName, StringComparison.OrdinalIgnoreCase) ? null : name;
    }
}
