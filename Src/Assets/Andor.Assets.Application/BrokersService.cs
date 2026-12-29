using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.Assets.Application;

public interface IBrokersService
{
    Task<ApplicationResult<List<BrokerSummaryOutput>?>> ListAsync(Guid accountId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> GetAsync(Guid accountId, Guid brokerId, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> UpdateBalanceAsync(Guid accountId, Guid brokerId, UpdateBrokerBalanceInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> CreateTransferAsync(Guid accountId, Guid brokerId, BrokerTransferInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> UpdateTransferAsync(Guid accountId, Guid brokerId, Guid entryId, BrokerTransferInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> DeleteTransferAsync(Guid accountId, Guid brokerId, Guid entryId, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerPartOutput?>> CreatePartAsync(Guid accountId, Guid brokerId, CreateBrokerPartInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerPartOutput?>> UpdatePartAsync(Guid accountId, Guid brokerId, Guid partId, UpdateBrokerPartInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> DeletePartAsync(Guid accountId, Guid brokerId, Guid partId, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> UpdatePartValuesAsync(Guid accountId, Guid brokerId, UpdateBrokerPartValuesInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerPartOutput?>> SavePartTargetsAsync(Guid accountId, Guid brokerId, Guid partId, SaveBrokerPartTargetsInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerDetailOutput?>> MergeAsync(Guid accountId, Guid brokerId, MergeBrokerInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<List<BrokerPartBySubjectOutput>?>> ListPartsBySubjectAsync(Guid accountId, int? subjectType, Guid? subjectId, CancellationToken cancellationToken);
}

public sealed class BrokersService(
    IBrokerRepository repository,
    IAccountsGateway accounts,
    TimeProvider clock,
    IHoldingRepository? holdingRepository = null) : IBrokersService
{
    public async Task<ApplicationResult<List<BrokerSummaryOutput>?>> ListAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<List<BrokerSummaryOutput>>();
        }

        var brokers = await repository.ListBrokersAsync(accountId, cancellationToken);
        var brokerIds = brokers.Select(b => b.Id).ToList();
        var entries = await repository.ListEntriesForBrokersAsync(accountId, brokerIds, cancellationToken);
        var parts = await repository.ListPartsForBrokersAsync(accountId, brokerIds, cancellationToken);

        var entriesByBroker = entries.GroupBy(e => e.BrokerId).ToDictionary(g => g.Key, g => g.ToList());
        var partsByBroker = parts.GroupBy(p => p.BrokerId).ToDictionary(g => g.Key, g => g.ToList());

        var result = brokers.Select(broker =>
        {
            var bEntries = entriesByBroker.GetValueOrDefault(broker.Id, []);
            var bParts = partsByBroker.GetValueOrDefault(broker.Id, []);
            var (balance, invested, yieldTotal, yieldPct, lastDate) = ComputeStats(broker, bEntries);
            return new BrokerSummaryOutput(
                broker.Id,
                broker.Name,
                broker.Institution,
                broker.Currency ?? access.Currency,
                balance,
                invested,
                yieldTotal,
                yieldPct,
                lastDate,
                bEntries.Count,
                bParts.Count,
                MapParts(bParts, balance));
        }).ToList();

        return ApplicationResult<List<BrokerSummaryOutput>?>.Success(Data: result);
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> GetAsync(
        Guid accountId, Guid brokerId, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var (entries, parts) = await EnsureInitializedAsync(broker, actorUserId, cancellationToken);
        var holdings = holdingRepository is null
            ? null
            : (await holdingRepository.ListByBrokerAsync(accountId, brokerId, cancellationToken)).Select(HoldingsService.ToOutput).ToList();
        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(broker, entries, parts, access.Currency, holdings));
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> UpdateBalanceAsync(
        Guid accountId, Guid brokerId, UpdateBrokerBalanceInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var newBalance = decimal.Round(input.NewBalance, 2);
        if (newBalance < 0m)
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.InvalidTransfer, "Balance cannot be negative.", "newBalance");
        }

        var (entries, parts) = await EnsureInitializedAsync(broker, actorUserId, cancellationToken);
        var currentBalance = ComputeBalance(broker, entries);
        var delta = decimal.Round(newBalance - currentBalance, 2);
        var now = clock.GetUtcNow().UtcDateTime;
        var date = input.Date ?? DateOnly.FromDateTime(now);

        if (delta != 0m)
        {
            var kind = delta > 0m ? BrokerEntryKind.Gain : BrokerEntryKind.Loss;
            var (res, entry) = BrokerEntry.Create(
                broker.Id, accountId, kind, date, Math.Abs(delta), input.Note, null, null, actorUserId, now);
            if (res.IsFailure || entry is null)
            {
                return FromDomainFailure<BrokerDetailOutput>(res);
            }

            await repository.AddEntryAsync(entry, cancellationToken);
            entries.Insert(0, entry);
        }

        broker.SyncBrokerBalance(newBalance, date, now);
        BrokerPartSplitter.RebalanceProportionally(parts, newBalance, now);
        await repository.SaveChangesAsync(cancellationToken);

        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(broker, entries, parts, access.Currency));
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> CreateTransferAsync(
        Guid accountId, Guid brokerId, BrokerTransferInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var direction = input.Direction?.Trim().ToLowerInvariant();
        if (direction is not ("deposit" or "withdrawal"))
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.InvalidTransfer, "Direction must be deposit or withdrawal.", "direction");
        }

        var amount = decimal.Round(input.Amount, 2);
        if (amount <= 0m)
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.InvalidTransfer, "Amount must be greater than zero.", "amount");
        }

        var (entries, parts) = await EnsureInitializedAsync(broker, actorUserId, cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var transferId = Guid.NewGuid();
        var movementName = string.IsNullOrWhiteSpace(input.Note)
            ? (direction == "deposit" ? $"Deposit to {broker.Name}" : $"Withdrawal from {broker.Name}")
            : $"{broker.Name}: {input.Note.Trim()}";

        var createdMovement = await accounts.CreateInvestmentTransferAsync(
            accountId, broker.Id, direction, amount, input.Date, input.PaymentMethodId, movementName, transferId, cancellationToken);
        if (createdMovement is null)
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.AccountsUnavailable, "Could not register transfer in Accounts.", "transfer");
        }

        var kind = direction == "deposit" ? BrokerEntryKind.Deposit : BrokerEntryKind.Withdrawal;
        var (res, entry) = BrokerEntry.Create(
            broker.Id, accountId, kind, input.Date, amount, input.Note,
            createdMovement.MovementId, createdMovement.PaymentMethodId, actorUserId, now);
        if (res.IsFailure || entry is null)
        {
            return FromDomainFailure<BrokerDetailOutput>(res);
        }

        await repository.AddEntryAsync(entry, cancellationToken);
        entries.Insert(0, entry);

        var newBalance = Math.Max(0m, ComputeBalance(broker, entries));
        broker.SyncBrokerBalance(newBalance, input.Date, now);

        if (kind == BrokerEntryKind.Deposit && parts.FirstOrDefault(p => p.Kind == BrokerPartKind.Free) is { } freePart)
        {
            freePart.SetValue(freePart.Value + amount, now);
        }
        else
        {
            BrokerPartSplitter.RebalanceProportionally(parts, newBalance, now);
        }

        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(broker, entries, parts, access.Currency));
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> UpdateTransferAsync(
        Guid accountId, Guid brokerId, Guid entryId, BrokerTransferInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var entry = await repository.GetEntryAsync(accountId, brokerId, entryId, cancellationToken);
        if (entry is null || entry.Kind is not (BrokerEntryKind.Deposit or BrokerEntryKind.Withdrawal))
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.EntryNotFound, "Transfer entry not found.", "entryId");
        }

        var direction = entry.Kind == BrokerEntryKind.Deposit ? "deposit" : "withdrawal";
        var amount = decimal.Round(input.Amount, 2);
        var paymentMethodId = input.PaymentMethodId ?? entry.PaymentMethodId;
        var movementName = string.IsNullOrWhiteSpace(input.Note)
            ? (direction == "deposit" ? $"Deposit to {broker.Name}" : $"Withdrawal from {broker.Name}")
            : $"{broker.Name}: {input.Note.Trim()}";

        if (entry.MovementId is { } movId && movId != Guid.Empty)
        {
            var updated = await accounts.UpdateInvestmentTransferAsync(
                accountId, movId, broker.Id, direction, amount, input.Date, paymentMethodId, movementName, cancellationToken);
            if (updated is null)
            {
                return Failure<BrokerDetailOutput>((int)AssetErrorCode.AccountsUnavailable, "Could not update transfer in Accounts.", "transfer");
            }
            paymentMethodId = updated.PaymentMethodId;
        }

        var res = entry.UpdateTransfer(input.Date, amount, paymentMethodId, input.Note);
        if (res.IsFailure)
        {
            return FromDomainFailure<BrokerDetailOutput>(res);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var entries = await repository.ListEntriesAsync(accountId, brokerId, cancellationToken);
        var parts = await repository.ListPartsAsync(accountId, brokerId, cancellationToken);
        var newBalance = Math.Max(0m, ComputeBalance(broker, entries));
        broker.SyncBrokerBalance(newBalance, input.Date, now);
        BrokerPartSplitter.RebalanceProportionally(parts, newBalance, now);

        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(broker, entries, parts, access.Currency));
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> DeleteTransferAsync(
        Guid accountId, Guid brokerId, Guid entryId, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var entry = await repository.GetEntryAsync(accountId, brokerId, entryId, cancellationToken);
        if (entry is null || entry.Kind is not (BrokerEntryKind.Deposit or BrokerEntryKind.Withdrawal))
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.EntryNotFound, "Transfer entry not found.", "entryId");
        }

        if (entry.MovementId is { } movId && movId != Guid.Empty)
        {
            var deleted = await accounts.DeleteInvestmentTransferAsync(accountId, movId, cancellationToken);
            if (!deleted)
            {
                return Failure<BrokerDetailOutput>((int)AssetErrorCode.AccountsUnavailable, "Could not delete transfer in Accounts.", "transfer");
            }
        }

        await repository.DeleteEntryAsync(entry, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        var now = clock.GetUtcNow().UtcDateTime;
        var entries = await repository.ListEntriesAsync(accountId, brokerId, cancellationToken);
        var parts = await repository.ListPartsAsync(accountId, brokerId, cancellationToken);
        var newBalance = Math.Max(0m, ComputeBalance(broker, entries));
        broker.SyncBrokerBalance(newBalance, DateOnly.FromDateTime(now), now);
        BrokerPartSplitter.RebalanceProportionally(parts, newBalance, now);
        await repository.SaveChangesAsync(cancellationToken);

        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(broker, entries, parts, access.Currency));
    }

    public async Task<ApplicationResult<BrokerPartOutput?>> CreatePartAsync(
        Guid accountId, Guid brokerId, CreateBrokerPartInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerPartOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerPartOutput>("Broker not found.");
        }

        if (!Enum.IsDefined(typeof(BrokerPartKind), input.Kind))
        {
            return Failure<BrokerPartOutput>((int)AssetErrorCode.InvalidParts, "Invalid part kind.", "kind");
        }

        BrokerPartSubjectType? subjectType = null;
        if (input.SubjectType.HasValue)
        {
            if (!Enum.IsDefined(typeof(BrokerPartSubjectType), input.SubjectType.Value))
            {
                return Failure<BrokerPartOutput>((int)AssetErrorCode.InvalidParts, "Invalid subject type.", "subjectType");
            }
            subjectType = (BrokerPartSubjectType)input.SubjectType.Value;
        }

        var (entries, parts) = await EnsureInitializedAsync(broker, actorUserId, cancellationToken);
        var balance = ComputeBalance(broker, entries);
        var now = clock.GetUtcNow().UtcDateTime;
        var order = parts.Count == 0 ? 0 : parts.Max(p => p.Order) + 1;

        var requestedValue = Math.Min(balance, Math.Max(0m, decimal.Round(input.Value, 2)));
        var (res, part) = BrokerPart.Create(
            broker.Id, accountId, (BrokerPartKind)input.Kind, input.Name, input.Color,
            requestedValue, subjectType, input.SubjectId, order, now);
        if (res.IsFailure || part is null)
        {
            return FromDomainFailure<BrokerPartOutput>(res);
        }

        // Deduct requested value from Free part first (or proportionally from existing parts)
        if (requestedValue > 0m && parts.Count > 0)
        {
            var free = parts.FirstOrDefault(p => p.Kind == BrokerPartKind.Free);
            if (free is not null && free.Value >= requestedValue)
            {
                free.SetValue(free.Value - requestedValue, now);
            }
            else
            {
                BrokerPartSplitter.RebalanceProportionally(parts, Math.Max(0m, balance - requestedValue), now);
            }
        }

        await repository.AddPartAsync(part, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        return ApplicationResult<BrokerPartOutput?>.Success(Data: MapPart(part, balance));
    }

    public async Task<ApplicationResult<BrokerPartOutput?>> UpdatePartAsync(
        Guid accountId, Guid brokerId, Guid partId, UpdateBrokerPartInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerPartOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerPartOutput>("Broker not found.");
        }

        var part = await repository.GetPartAsync(accountId, brokerId, partId, cancellationToken);
        if (part is null)
        {
            return Failure<BrokerPartOutput>((int)AssetErrorCode.PartNotFound, "Part not found.", "partId");
        }

        BrokerPartKind? kind = null;
        if (input.Kind.HasValue)
        {
            if (!Enum.IsDefined(typeof(BrokerPartKind), input.Kind.Value))
            {
                return Failure<BrokerPartOutput>((int)AssetErrorCode.InvalidParts, "Invalid part kind.", "kind");
            }
            kind = (BrokerPartKind)input.Kind.Value;
        }

        BrokerPartSubjectType? subjectType = null;
        if (input.SubjectType.HasValue)
        {
            if (!Enum.IsDefined(typeof(BrokerPartSubjectType), input.SubjectType.Value))
            {
                return Failure<BrokerPartOutput>((int)AssetErrorCode.InvalidParts, "Invalid subject type.", "subjectType");
            }
            subjectType = (BrokerPartSubjectType)input.SubjectType.Value;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var res = part.UpdateMetadata(input.Name, input.Color, kind, subjectType, input.SubjectId, now);
        if (res.IsFailure)
        {
            return FromDomainFailure<BrokerPartOutput>(res);
        }

        await repository.SaveChangesAsync(cancellationToken);
        var entries = await repository.ListEntriesAsync(accountId, brokerId, cancellationToken);
        var balance = ComputeBalance(broker, entries);
        return ApplicationResult<BrokerPartOutput?>.Success(Data: MapPart(part, balance));
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> DeletePartAsync(
        Guid accountId, Guid brokerId, Guid partId, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var parts = await repository.ListPartsAsync(accountId, brokerId, cancellationToken);
        var target = parts.FirstOrDefault(p => p.Id == partId);
        if (target is null)
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.PartNotFound, "Part not found.", "partId");
        }

        var remaining = parts.Where(p => p.Id != partId).ToList();
        var now = clock.GetUtcNow().UtcDateTime;
        if (remaining.Count > 0 && target.Value > 0m)
        {
            var receiver = remaining.FirstOrDefault(p => p.Kind == BrokerPartKind.Free)
                ?? remaining.OrderByDescending(p => p.Value).ThenBy(p => p.Order).First();
            receiver.SetValue(receiver.Value + target.Value, now);
        }

        if (holdingRepository is not null)
        {
            await holdingRepository.DetachPartAsync(accountId, target.Id, now, cancellationToken);
        }

        await repository.DeletePartAsync(target, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        var entries = await repository.ListEntriesAsync(accountId, brokerId, cancellationToken);
        var holdings = holdingRepository is null
            ? null
            : (await holdingRepository.ListByBrokerAsync(accountId, brokerId, cancellationToken)).Select(HoldingsService.ToOutput).ToList();
        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(broker, entries, remaining, access.Currency, holdings));
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> UpdatePartValuesAsync(
        Guid accountId, Guid brokerId, UpdateBrokerPartValuesInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var (entries, parts) = await EnsureInitializedAsync(broker, actorUserId, cancellationToken);
        var balance = ComputeBalance(broker, entries);
        var items = input.Parts ?? [];
        var byId = items.ToDictionary(x => x.PartId, x => decimal.Round(x.Value, 2));

        if (parts.Any(p => !byId.ContainsKey(p.Id)) || byId.Values.Any(v => v < 0m))
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.InvalidParts, "All parts must be provided with non-negative values.", "parts");
        }

        var total = parts.Sum(p => byId[p.Id]);
        if (Math.Abs(total - balance) > 0.01m)
        {
            return Failure<BrokerDetailOutput>(
                (int)AssetErrorCode.InvalidParts,
                $"Part values sum ({total:0.00}) must match broker balance ({balance:0.00}).",
                "parts");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var part in parts)
        {
            part.SetValue(byId[part.Id], now);
        }

        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(broker, entries, parts, access.Currency));
    }

    public async Task<ApplicationResult<BrokerPartOutput?>> SavePartTargetsAsync(
        Guid accountId, Guid brokerId, Guid partId, SaveBrokerPartTargetsInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerPartOutput>();
        }

        var broker = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<BrokerPartOutput>("Broker not found.");
        }

        var part = await repository.GetPartAsync(accountId, brokerId, partId, cancellationToken);
        if (part is null)
        {
            return Failure<BrokerPartOutput>((int)AssetErrorCode.PartNotFound, "Part not found.", "partId");
        }

        var items = input.Targets ?? [];
        if (items.Count > 0)
        {
            var sum = items.Sum(x => decimal.Round(x.TargetPercent, 2));
            if (Math.Abs(sum - 100m) > 0.01m)
            {
                return Failure<BrokerPartOutput>(
                    (int)AssetErrorCode.InvalidParts,
                    $"Target percentages must sum to 100% (got {sum:0.##}%).",
                    "targets");
            }
        }

        var created = new List<BrokerPartTarget>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var (res, target) = BrokerPartTarget.Create(
                part.Id, broker.Id, accountId, item.BucketKey, item.Label,
                item.TargetPercent, item.CurrentPercent, item.Color, i);
            if (res.IsFailure || target is null)
            {
                return FromDomainFailure<BrokerPartOutput>(res);
            }
            created.Add(target);
        }

        await repository.ReplacePartTargetsAsync(part.Id, created, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        var reloaded = await repository.GetPartAsync(accountId, brokerId, partId, cancellationToken);
        var entries = await repository.ListEntriesAsync(accountId, brokerId, cancellationToken);
        var balance = ComputeBalance(broker, entries);
        return ApplicationResult<BrokerPartOutput?>.Success(Data: MapPart(reloaded ?? part, balance));
    }

    public async Task<ApplicationResult<BrokerDetailOutput?>> MergeAsync(
        Guid accountId, Guid brokerId, MergeBrokerInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<BrokerDetailOutput>();
        }

        if (brokerId == input.TargetBrokerId || input.TargetBrokerId == Guid.Empty)
        {
            return Failure<BrokerDetailOutput>((int)AssetErrorCode.MergeSameBroker, "Select a different target broker.", "targetBrokerId");
        }

        var source = await repository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        var target = await repository.GetBrokerAsync(accountId, input.TargetBrokerId, cancellationToken);
        if (source is null || target is null)
        {
            return NotFound<BrokerDetailOutput>("Broker not found.");
        }

        var (sourceEntries, sourceParts) = await EnsureInitializedAsync(source, actorUserId, cancellationToken);
        var (targetEntries, targetParts) = await EnsureInitializedAsync(target, actorUserId, cancellationToken);

        var sourceBalance = ComputeBalance(source, sourceEntries);
        var targetBalance = ComputeBalance(target, targetEntries);
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);

        if (sourceBalance > 0m)
        {
            var (res, mergeEntry) = BrokerEntry.Create(
                target.Id, accountId, BrokerEntryKind.Merge, today, sourceBalance,
                $"Merged from {source.Name}", null, null, actorUserId, now);
            if (res.IsFailure || mergeEntry is null)
            {
                return FromDomainFailure<BrokerDetailOutput>(res);
            }

            await repository.AddEntryAsync(mergeEntry, cancellationToken);
            targetEntries.Insert(0, mergeEntry);
        }

        var nextOrder = targetParts.Count == 0 ? 0 : targetParts.Max(p => p.Order) + 1;
        var targetFree = targetParts.FirstOrDefault(p => p.Kind == BrokerPartKind.Free);
        foreach (var sp in sourceParts)
        {
            if (sp.Kind == BrokerPartKind.Free && targetFree is not null)
            {
                targetFree.SetValue(targetFree.Value + sp.Value, now);
                await repository.DeletePartAsync(sp, cancellationToken);
            }
            else if (sp.Value > 0m || sp.Kind == BrokerPartKind.Subject)
            {
                sp.ReassignBroker(target.Id, nextOrder++, now);
                targetParts.Add(sp);
            }
            else
            {
                await repository.DeletePartAsync(sp, cancellationToken);
            }
        }

        if (holdingRepository is not null)
        {
            await holdingRepository.MoveBrokerHoldingsAsync(accountId, source.Id, target.Id, null, now, cancellationToken);
        }

        var newTargetBalance = decimal.Round(targetBalance + sourceBalance, 2);
        target.SyncBrokerBalance(newTargetBalance, today, now);
        source.SyncBrokerBalance(0m, today, now);
        source.Archive(now);

        await repository.SaveChangesAsync(cancellationToken);
        var holdings = holdingRepository is null
            ? null
            : (await holdingRepository.ListByBrokerAsync(accountId, target.Id, cancellationToken)).Select(HoldingsService.ToOutput).ToList();
        return ApplicationResult<BrokerDetailOutput?>.Success(Data: MapDetail(target, targetEntries, targetParts, access.Currency, holdings));
    }

    public async Task<ApplicationResult<List<BrokerPartBySubjectOutput>?>> ListPartsBySubjectAsync(
        Guid accountId, int? subjectType, Guid? subjectId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<List<BrokerPartBySubjectOutput>>();
        }

        BrokerPartSubjectType? parsedType = null;
        if (subjectType.HasValue)
        {
            if (!Enum.IsDefined(typeof(BrokerPartSubjectType), subjectType.Value))
            {
                return Failure<List<BrokerPartBySubjectOutput>>((int)AssetErrorCode.InvalidParts, "Invalid subject type.", "subjectType");
            }
            parsedType = (BrokerPartSubjectType)subjectType.Value;
        }

        var parts = await repository.ListPartsBySubjectAsync(accountId, parsedType, subjectId, cancellationToken);
        var brokers = (await repository.ListBrokersAsync(accountId, cancellationToken)).ToDictionary(b => b.Id);

        var result = parts
            .Where(p => brokers.ContainsKey(p.BrokerId) && p.SubjectType.HasValue && p.SubjectId.HasValue)
            .Select(p =>
            {
                var broker = brokers[p.BrokerId];
                return new BrokerPartBySubjectOutput(
                    p.Id,
                    broker.Id,
                    broker.Name,
                    p.Name,
                    p.Value,
                    broker.Currency ?? access.Currency,
                    (int)p.SubjectType!.Value,
                    p.SubjectId!.Value);
            })
            .ToList();

        return ApplicationResult<List<BrokerPartBySubjectOutput>?>.Success(Data: result);
    }

    private async Task<(List<BrokerEntry> Entries, List<BrokerPart> Parts)> EnsureInitializedAsync(
        Asset broker, Guid userId, CancellationToken cancellationToken)
    {
        var entries = await repository.ListEntriesAsync(broker.AccountId, broker.Id, cancellationToken);
        var parts = await repository.ListPartsAsync(broker.AccountId, broker.Id, cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var dirty = false;

        if (entries.Count == 0)
        {
            var (_, opening) = BrokerEntry.Create(
                broker.Id, broker.AccountId, BrokerEntryKind.Opening, broker.ValueDate,
                Math.Max(0m, broker.CurrentValue), null, null, null, userId, now);
            if (opening is not null)
            {
                await repository.AddEntryAsync(opening, cancellationToken);
                entries.Add(opening);
                dirty = true;
            }
        }

        if (parts.Count == 0)
        {
            var balance = ComputeBalance(broker, entries);
            var (_, free) = BrokerPart.Create(
                broker.Id, broker.AccountId, BrokerPartKind.Free, "General", "#6366F1",
                balance, null, null, 0, now);
            if (free is not null)
            {
                await repository.AddPartAsync(free, cancellationToken);
                parts.Add(free);
                dirty = true;
            }
        }

        if (dirty)
        {
            await repository.SaveChangesAsync(cancellationToken);
        }

        return (entries, parts);
    }

    private static decimal ComputeBalance(Asset broker, IReadOnlyList<BrokerEntry> entries)
        => entries.Count == 0
            ? Math.Max(0m, broker.CurrentValue)
            : Math.Max(0m, decimal.Round(entries.Sum(e => e.SignedAmount), 2));

    private static (decimal Balance, decimal Invested, decimal YieldTotal, decimal YieldPct, DateOnly LastDate) ComputeStats(
        Asset broker, IReadOnlyList<BrokerEntry> entries)
    {
        var balance = ComputeBalance(broker, entries);
        var invested = entries.Count == 0
            ? balance
            : decimal.Round(entries
                .Where(e => e.Kind is BrokerEntryKind.Opening or BrokerEntryKind.Deposit or BrokerEntryKind.Withdrawal or BrokerEntryKind.Merge)
                .Sum(e => e.SignedAmount), 2);
        var yieldTotal = decimal.Round(balance - invested, 2);
        var yieldPct = invested > 0m ? decimal.Round((yieldTotal / invested) * 100m, 2) : 0m;
        var lastDate = entries.Count > 0 ? entries.Max(e => e.Date) : broker.ValueDate;
        return (balance, invested, yieldTotal, yieldPct, lastDate);
    }

    private static BrokerDetailOutput MapDetail(
        Asset broker,
        IReadOnlyList<BrokerEntry> entries,
        IReadOnlyList<BrokerPart> parts,
        string defaultCurrency,
        IReadOnlyList<HoldingOutput>? holdings = null)
    {
        var (balance, invested, yieldTotal, yieldPct, lastDate) = ComputeStats(broker, entries);
        return new BrokerDetailOutput(
            broker.Id,
            broker.Name,
            broker.Institution,
            broker.Currency ?? defaultCurrency,
            balance,
            invested,
            yieldTotal,
            yieldPct,
            lastDate,
            entries
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.CreatedAt)
                .Select(e => new BrokerEntryOutput(
                    e.Id, e.BrokerId, (int)e.Kind, e.Date, e.Amount, e.SignedAmount,
                    e.Note, e.MovementId, e.PaymentMethodId, e.CreatedAt))
                .ToList(),
            MapParts(parts, balance),
            holdings);
    }

    private static List<BrokerPartOutput> MapParts(IReadOnlyList<BrokerPart> parts, decimal balance)
        => parts.OrderBy(p => p.Order).ThenBy(p => p.CreatedAt).Select(p => MapPart(p, balance)).ToList();

    private static BrokerPartOutput MapPart(BrokerPart part, decimal balance)
    {
        var share = balance > 0m ? decimal.Round((part.Value / balance) * 100m, 2) : 0m;
        var targets = part.Targets
            .OrderBy(t => t.Order)
            .Select(t => new BrokerPartTargetOutput(
                t.Id, t.BucketKey, t.Label, t.TargetPercent, t.CurrentPercent, t.Color, t.Order))
            .ToList();

        return new BrokerPartOutput(
            part.Id,
            part.BrokerId,
            (int)part.Kind,
            part.Name,
            part.Color,
            part.Value,
            share,
            part.SubjectType.HasValue ? (int)part.SubjectType.Value : null,
            part.SubjectId,
            part.Order,
            targets);
    }

    private static ApplicationResult<T?> Forbidden<T>() where T : class
        => ApplicationResult<T?>.Failure([new ErrorModel((int)AssetErrorCode.Forbidden, "Forbidden.", "accountId")]);

    private static ApplicationResult<T?> NotFound<T>(string message) where T : class
        => ApplicationResult<T?>.Failure([new ErrorModel((int)AssetErrorCode.AssetNotFound, message, "brokerId")]);

    private static ApplicationResult<T?> Failure<T>(int code, string message, string field) where T : class
        => ApplicationResult<T?>.Failure([new ErrorModel(code, message, field)]);

    private static ApplicationResult<T?> FromDomainFailure<T>(Andor.Foundation.Domain.ValuesObjects.DomainResult result) where T : class
        => ApplicationResult<T?>.Failure(
            result.Errors.Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName)).ToList());
}
