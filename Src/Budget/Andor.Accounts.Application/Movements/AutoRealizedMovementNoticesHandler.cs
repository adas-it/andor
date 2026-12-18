using System.Text.Json;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Accounts.DomainEvents;

namespace Andor.Accounts.Application.Movements;

/// <summary>
/// One job: sends the "movements-auto-realized" notice when <see cref="AccountMovementsAutoRealizedDomainEvent"/>
/// arrives from the Accounts topic.
/// </summary>
public sealed class AutoRealizedMovementNoticesHandler(PlannedMovementNotices notices) : IAccountEventHandler
{
    private sealed record AutoRealizedMessage(Guid Id, DateOnly Today, List<AutoRealizedMovementItem>? Realized);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (subject != nameof(AccountMovementsAutoRealizedDomainEvent))
        {
            return;
        }

        var message = JsonSerializer.Deserialize<AutoRealizedMessage>(body);
        if (message is not { Realized.Count: > 0 })
        {
            return;
        }

        var realized = message.Realized
            .Select(x => new RealizedMovement(x.Id, x.Name, x.Value, x.Date))
            .ToList();

        await notices.SendAutoRealizedAsync(message.Id, message.Today, realized, cancellationToken);
    }
}
