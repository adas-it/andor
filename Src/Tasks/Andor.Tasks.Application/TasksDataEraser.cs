namespace Andor.Tasks.Application;

/// <summary>The fields Tasks reads from Accounts' <c>AccountDeletedDomainEvent</c> (Id is the account).</summary>
public sealed record AccountDeletedMessage(Guid Id)
{
    public const string Subject = "AccountDeletedDomainEvent";
}

public interface ITasksDataEraser
{
    /// <summary>Removes all planning tasks of an account. Safe to repeat.</summary>
    Task EraseAsync(Guid accountId, CancellationToken cancellationToken);
}
