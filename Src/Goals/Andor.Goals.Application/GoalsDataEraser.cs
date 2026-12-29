namespace Andor.Goals.Application;

/// <summary>The fields Goals reads from Accounts' <c>AccountDeletedDomainEvent</c> (Id is the account).</summary>
public sealed record AccountDeletedMessage(Guid Id)
{
    public const string Subject = "AccountDeletedDomainEvent";
}

public interface IGoalsDataEraser
{
    /// <summary>Removes all goals and their funding links for an account. Safe to repeat.</summary>
    Task EraseAsync(Guid accountId, CancellationToken cancellationToken);
}
