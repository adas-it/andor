using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;

namespace Andor.Communications.Application.Notifications;

/// <summary>Whether a person receives marketing e-mails: from the profile, or from the link at the end of an e-mail.</summary>
public interface IMarketingPreferenceService
{
    /// <summary>False when the user is not known here yet.</summary>
    Task<bool> GetAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> SetAsync(Guid userId, bool accepts, CancellationToken cancellationToken);

    /// <summary>False when the token is nobody's.</summary>
    Task<bool> SetByTokenAsync(string? token, bool accepts, CancellationToken cancellationToken);
}

public sealed class MarketingPreferenceService(ICommandsRecipientRepository recipients) : IMarketingPreferenceService
{
    public async Task<bool> GetAsync(Guid userId, CancellationToken cancellationToken)
        => (await recipients.GetByIdAsync(RecipientId.Load(userId), cancellationToken))?.AcceptsMarketing ?? false;

    public async Task<bool> SetAsync(Guid userId, bool accepts, CancellationToken cancellationToken)
    {
        var recipient = await recipients.GetByIdAsync(RecipientId.Load(userId), cancellationToken);
        if (recipient is null)
        {
            return false;
        }

        recipient.SetMarketingPreference(accepts);
        await recipients.PersistAsync(recipient, cancellationToken);
        return true;
    }

    public async Task<bool> SetByTokenAsync(string? token, bool accepts, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64)
        {
            return false;
        }

        var recipient = await recipients.GetByUnsubscribeTokenAsync(token, cancellationToken);
        if (recipient is null)
        {
            return false;
        }

        recipient.SetMarketingPreference(accepts);
        await recipients.PersistAsync(recipient, cancellationToken);
        return true;
    }
}
