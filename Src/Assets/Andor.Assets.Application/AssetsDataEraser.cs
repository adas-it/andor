namespace Andor.Assets.Application;

/// <summary>The fields Assets reads from Accounts' <c>AccountDeletedDomainEvent</c> (Id is the account).</summary>
public sealed record AccountDeletedMessage(Guid Id)
{
    public const string Subject = "AccountDeletedDomainEvent";
}

public interface IAssetsDataEraser
{
    /// <summary>Removes assets, valuations, attachments and stored files of an account. Safe to repeat.</summary>
    Task EraseAsync(Guid accountId, CancellationToken cancellationToken);
}
