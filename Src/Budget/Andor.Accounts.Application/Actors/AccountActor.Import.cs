using System.Text.Json;
using Akka.Actor;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Import;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.Imports;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// Spreadsheet import: every row goes through the same rules as a single movement (subcategory and method of the
/// account, active method, card invoice, name, monthly limit). One failure and nothing is saved; otherwise all the
/// movements, their history and the batch go in one save.
/// </summary>
public partial class AccountActor
{
    private static readonly JsonSerializerOptions ImportJson = new(JsonSerializerDefaults.Web);

    private void ReadyImport() => ReceiveAsync<ImportFinancialMovementsCommand>(HandleImportAsync);

    private async Task HandleImportAsync(ImportFinancialMovementsCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        var lookup = scope.ServiceProvider.GetRequiredService<IMovementHistoryLookup>();

        // the same key again: the stored answer, nothing imported twice
        if (await lookup.ImportResultAsync(_account!.Id.Value, cmd.IdempotencyKey, cmd.CancellationToken) is { } stored)
        {
            Sender.Tell((DomainResult.Success(), JsonSerializer.Deserialize<ImportResultOutput>(stored, ImportJson)));
            return;
        }

        var membership = _account.CheckMember(cmd.CurrentUser.UserId);
        if (membership.IsFailure)
        {
            Sender.Tell((membership, (ImportResultOutput?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var batchId = Guid.NewGuid();
        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account.BillingOwnerUserId, EntitlementCatalog.Limits.MonthlyTransactionsMax,
            cmd.CancellationToken);
        var usage = scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>();
        var inMonth = new Dictionary<(int, int), long>();
        var movements = new List<FinancialMovement>();
        var repeating = new List<(Guid RecurrenceId, FinancialMovement Movement)>();
        var errors = new List<ImportLineErrorOutput>();

        static IEnumerable<ImportLineErrorOutput> Errors(int line, DomainResult result)
            => result.Errors.Select(e => new ImportLineErrorOutput(line, e.FieldName, e.Message));

        foreach (var row in cmd.Rows)
        {
            var (resolved, details) = Resolve(row.Data);
            if (details == null)
            {
                errors.AddRange(Errors(row.Line, resolved));
                continue;
            }

            Guid? recurrenceId = row.RepeatMonthly ? Guid.NewGuid() : null;
            if (recurrenceId is not null)
            {
                details = details with { RecurrenceId = recurrenceId };
            }

            var (created, movement) = FinancialMovement.Create(FinancialMovementId.New(), details, _account, cmd.CurrentUser.UserId, now,
                cmd.Origin, Path.GetFileName(cmd.FileName));
            if (movement == null)
            {
                errors.AddRange(Errors(row.Line, created));
                continue;
            }

            var month = (movement.Date.Year, movement.Date.Month);
            if (!inMonth.TryGetValue(month, out var count))
            {
                count = await usage.CountTransactionsInMonthAsync(_account.Id.Value, movement.Date, cmd.CancellationToken);
            }

            var added = _account.AddFinancialMovement(movement, cmd.CurrentUser.UserId, monthlyLimit, count);
            if (added.IsFailure)
            {
                errors.AddRange(Errors(row.Line, added));
                continue;
            }

            inMonth[month] = count + 1;
            movement.MarkImported(batchId);
            movements.Add(movement);
            if (recurrenceId is { } rid)
            {
                repeating.Add((rid, movement));
            }
        }

        if (errors.Count > 0)
        {
            _account.ClearEvents(); // nothing is saved: drop what the valid rows raised
            Sender.Tell((DomainResult.Success(), new ImportResultOutput(0, null, 0, [], errors)));
            return;
        }

        foreach (var movement in movements)
        {
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            repo.AddMovementEvent(FinancialMovementEvent.New(movement, MovementEventAction.Created, cmd.CurrentUser.UserId,
                FinancialMovementEvent.OriginOf(cmd.Origin), now, MovementState.Diff(null, MovementState.Of(movement)), Path.GetFileName(cmd.FileName)));
        }

        foreach (var (recurrenceId, movement) in repeating)
        {
            repo.AddRecurrence(Andor.Accounts.Domain.RecurringMovements.RecurringMovement.FromMovement(recurrenceId, movement,
                cmd.CurrentUser.UserId, now));
        }

        var invoices = movements.Where(m => m.IsCreditPurchase && m.InvoiceYear is not null && m.InvoiceMonth is not null)
            .GroupBy(m => (CardId: m.PaymentMethodId.Value, Card: m.RequiredPaymentMethod.Name.Value ?? string.Empty, Year: m.InvoiceYear!.Value, Month: m.InvoiceMonth!.Value))
            .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month).ThenBy(g => g.Key.Card)
            .Select(g => new ImportInvoiceOutput(g.Key.CardId.ToString(), g.Key.Card, g.Key.Year, g.Key.Month, g.Count()))
            .ToList();
        var output = new ImportResultOutput(movements.Count, batchId.ToString(), movements.Count(m => m.IsCreditPurchase), invoices, [])
        {
            MovementIds = movements.Select(m => m.Id.Value.ToString()).ToList(),
        };

        if (cmd.AnnounceImport)
        {
            _account.RecordImport(batchId, movements.Count, cmd.Skipped, Path.GetFileName(cmd.FileName), cmd.CurrentUser.UserId);
            _account.RaiseFinancialMovementsImported(batchId, movements.Count, Path.GetFileName(cmd.FileName), cmd.CurrentUser.UserId);
        }
        repo.AddImportBatch(ImportBatch.New(batchId, _account.Id.Value, cmd.IdempotencyKey, cmd.FileName, movements.Count,
            cmd.CurrentUser.UserId, now, JsonSerializer.Serialize(output, ImportJson)));
        await repo.PersistAsync(_account, cmd.CancellationToken);
        if (repeating.Count > 0)
        {
            await GenerateRecurrencesAsync(DateOnly.FromDateTime(now), cmd.CancellationToken);
        }

        Sender.Tell((DomainResult.Success(), (ImportResultOutput?)output));
    }
}
