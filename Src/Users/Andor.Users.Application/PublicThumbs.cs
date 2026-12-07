namespace Andor.Users.Application;

public interface IThumbSharingStore
{
    Task<bool> IsPublicAsync(Guid userId, CancellationToken cancellationToken);

    Task SetPublicAsync(Guid userId, bool publicThumb, CancellationToken cancellationToken);

    Task<Guid?> FindUserByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Counts one search of the user; false when all of them were already used.</summary>
    Task<bool> TrySpendSearchAsync(Guid userId, int limit, CancellationToken cancellationToken);
}

public interface IPublicThumbService
{
    Task<bool> IsPublicAsync(Guid userId, CancellationToken cancellationToken);

    Task SetPublicAsync(Guid userId, bool publicThumb, CancellationToken cancellationToken);

    /// <summary>The small picture of someone who made it public, or null.</summary>
    Task<byte[]?> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The same by e-mail, a limited number of times for each caller.</summary>
    Task<byte[]?> SearchAsync(Guid callerId, string email, CancellationToken cancellationToken);
}

/// <summary>
/// The thumbnail others may see, only when its owner turned it on. Every "no" looks the same (no account, option off,
/// no picture, searches used up), so the answer does not tell whether an e-mail has an account.
/// </summary>
public sealed class PublicThumbService(IThumbSharingStore sharing, IAvatarService avatars) : IPublicThumbService
{
    /// <summary>Searches by e-mail each user has, in total.</summary>
    public const int MaxSearches = 10;

    public Task<bool> IsPublicAsync(Guid userId, CancellationToken cancellationToken)
        => sharing.IsPublicAsync(userId, cancellationToken);

    public Task SetPublicAsync(Guid userId, bool publicThumb, CancellationToken cancellationToken)
        => sharing.SetPublicAsync(userId, publicThumb, cancellationToken);

    public async Task<byte[]?> GetAsync(Guid userId, CancellationToken cancellationToken)
        => await sharing.IsPublicAsync(userId, cancellationToken)
            ? await avatars.GetAsync(userId, thumb: true, cancellationToken)
            : null;

    public async Task<byte[]?> SearchAsync(Guid callerId, string email, CancellationToken cancellationToken)
    {
        // counted before looking: a search that finds nothing is still a search
        if (!await sharing.TrySpendSearchAsync(callerId, MaxSearches, cancellationToken))
        {
            return null;
        }

        return await sharing.FindUserByEmailAsync(email, cancellationToken) is { } userId
            ? await GetAsync(userId, cancellationToken)
            : null;
    }
}
