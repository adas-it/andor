using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Infrastructure;

/// <summary>The parts of the account aggregate a save has to reconcile with the database.</summary>
[Flags]
public enum AccountWrite
{
    /// <summary>Only the events (Outbox) and the last update time: movements and their attachments.</summary>
    None = 0,
    Root = 1,
    Categories = 2,
    SubCategories = 4,
    PaymentMethods = 8,
    Members = 16,
    All = Root | Categories | SubCategories | PaymentMethods | Members,
}

/// <summary>
/// Reads the pending events (and the classification marked as modified) to tell what the save must touch, so that
/// saving a movement does not read nor write categories, payment methods, members or invites.
/// </summary>
public static class AccountChanges
{
    public static AccountWrite Of(Account account)
    {
        var write = account.Events.Aggregate(AccountWrite.None, (parts, e) => parts | Of(e));

        if (account.ModifiedCategoryIds.Count > 0)
        {
            write |= AccountWrite.Categories | AccountWrite.Root;
        }

        if (account.ModifiedSubCategoryIds.Count > 0)
        {
            write |= AccountWrite.SubCategories | AccountWrite.Root;
        }

        if (account.ModifiedPaymentMethodIds.Count > 0)
        {
            write |= AccountWrite.PaymentMethods | AccountWrite.Root;
        }

        return write;
    }

    private static AccountWrite Of(DomainEvent domainEvent) => domainEvent switch
    {
        MovementDomainEvent or AccountFinancialMovementsImportedDomainEvent or AccountUpgradeRequestedDomainEvent => AccountWrite.None,
        AccountDetailsUpdatedDomainEvent or AccountStartMonthSetDomainEvent or AccountOpeningBalanceSetDomainEvent or
            AccountDeletedDomainEvent or AccountClassificationChangedDomainEvent => AccountWrite.Root,
        AccountCategoryAddedDomainEvent => AccountWrite.Root | AccountWrite.Categories,
        AccountSubCategoryAddedDomainEvent => AccountWrite.Root | AccountWrite.SubCategories,
        AccountPaymentMethodAddedDomainEvent => AccountWrite.Root | AccountWrite.PaymentMethods,
        // members and invites change together (invite, accept, remove, role)
        AccountMemberAddedDomainEvent or AccountMemberRemovedDomainEvent or AccountMemberInvitedDomainEvent or
            AccountMemberInviteAcceptedDomainEvent or AccountMemberInviteDeclinedDomainEvent or
            AccountMemberInviteNoticeDomainEvent => AccountWrite.Root | AccountWrite.Members,
        // an event not listed here saves everything: slower, never lossy
        _ => AccountWrite.All,
    };
}
