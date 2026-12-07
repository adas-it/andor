namespace Andor.Chat.Application;

/// <summary>The fields the chat reads from Accounts' <c>AccountDeletedDomainEvent</c> (Id is the account).</summary>
public sealed record AccountDeletedMessage(Guid Id)
{
    public const string Subject = "AccountDeletedDomainEvent";
}

public interface IChatDataEraser
{
    /// <summary>Removes the messages, topics and read marks of an account. Safe to repeat.</summary>
    Task EraseAsync(Guid accountId, CancellationToken cancellationToken);
}
