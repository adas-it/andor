namespace Andor.Identity.Application;

/// <summary>Sends the link of "forgot password" by e-mail.</summary>
public interface IPasswordResetSender
{
    /// <summary>False until the queue and the public address are configured: the screens then hide the option.</summary>
    bool IsAvailable { get; }

    /// <summary>Queues the e-mail without making the caller wait, so the answer takes the same time for any address.</summary>
    /// <param name="client">The app the person asked from (a Lemven one keeps its look on the pages of the link).</param>
    void Send(Guid userId, string email, string? name, string ticket, string? acceptLanguage, string? client = null);
}
