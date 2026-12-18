using System.Text.Json;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.ValueObjects;

namespace Andor.Accounts.Application.Movements;

/// <summary>
/// One job: generates recurring planned movements after an import that created recurrences.
/// </summary>
public sealed class ImportedRecurrencesHandler(IRecurringMovementsService recurrences) : IAccountEventHandler
{
    private sealed record ImportedMessage(Guid Id, bool HasRecurrences);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (subject != nameof(AccountFinancialMovementsImportedDomainEvent))
        {
            return;
        }

        var message = JsonSerializer.Deserialize<ImportedMessage>(body);
        if (message is not { HasRecurrences: true } || message.Id == Guid.Empty)
        {
            return;
        }

        _ = await recurrences.GenerateAsync(AccountId.Load(message.Id), cancellationToken);
    }
}
