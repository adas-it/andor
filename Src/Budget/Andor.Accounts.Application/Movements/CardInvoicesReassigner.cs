using System.Text.Json;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Authorizations.Domain;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Application.Movements;

/// <summary>
/// One job: a card's closing day changed (<see cref="AccountClassificationChangedDomainEvent.ClosingDay"/>), so its purchases
/// go to the invoices of the new day. Running it twice changes nothing.
/// </summary>
public sealed class CardInvoicesReassigner(IAccountCommandsService commands, ILogger<CardInvoicesReassigner> logger)
    : IAccountEventHandler
{
    private sealed record Changed(Guid Id, Guid UserId, Guid EntityId, CardClosingDayChange? ClosingDay);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (subject != nameof(AccountClassificationChangedDomainEvent) ||
            JsonSerializer.Deserialize<Changed>(body) is not { ClosingDay: not null } changed)
        {
            return;
        }

        var result = await commands.ReassignCardInvoicesAsync(new ReassignCardInvoicesCommand(AccountId.Load(changed.Id),
            PaymentMethodId.Load(changed.EntityId), new ApplicationUser(changed.UserId, "User", true, "TenantA"), cancellationToken));
        if (result.IsFailure)
        {
            // a failure here is not worth a retry loop: the next change of the closing day recalculates everything again
            logger.LogWarning("The invoices of card {CardId} of account {AccountId} were not recalculated: {Errors}.",
                changed.EntityId, changed.Id, string.Join("; ", result.Errors.Select(e => e.Message)));
        }
    }
}
