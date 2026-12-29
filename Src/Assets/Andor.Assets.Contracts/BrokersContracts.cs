namespace Andor.Assets.Contracts;

public sealed record BrokerEntryOutput(
    Guid Id,
    Guid BrokerId,
    int Kind,
    DateOnly Date,
    decimal Amount,
    decimal SignedAmount,
    string? Note,
    Guid? MovementId,
    Guid? PaymentMethodId,
    DateTime CreatedAt);

public sealed record BrokerPartTargetOutput(
    Guid Id,
    string BucketKey,
    string Label,
    decimal TargetPercent,
    decimal CurrentPercent,
    string? Color,
    int Order);

public sealed record BrokerPartOutput(
    Guid Id,
    Guid BrokerId,
    int Kind,
    string Name,
    string? Color,
    decimal Value,
    decimal SharePercent,
    int? SubjectType,
    Guid? SubjectId,
    int Order,
    IReadOnlyList<BrokerPartTargetOutput> Targets);

public sealed record BrokerSummaryOutput(
    Guid Id,
    string Name,
    string? Institution,
    string Currency,
    decimal CurrentBalance,
    decimal InvestedTotal,
    decimal YieldTotal,
    decimal YieldPercent,
    DateOnly LastUpdatedDate,
    int EntriesCount,
    int PartsCount,
    IReadOnlyList<BrokerPartOutput> Parts);

public sealed record BrokerDetailOutput(
    Guid Id,
    string Name,
    string? Institution,
    string Currency,
    decimal CurrentBalance,
    decimal InvestedTotal,
    decimal YieldTotal,
    decimal YieldPercent,
    DateOnly LastUpdatedDate,
    IReadOnlyList<BrokerEntryOutput> Entries,
    IReadOnlyList<BrokerPartOutput> Parts,
    IReadOnlyList<HoldingOutput>? Holdings = null);

public sealed record BrokerPartBySubjectOutput(
    Guid PartId,
    Guid BrokerId,
    string BrokerName,
    string PartName,
    decimal Value,
    string Currency,
    int SubjectType,
    Guid SubjectId);

public sealed record UpdateBrokerBalanceInput(
    decimal NewBalance,
    DateOnly? Date = null,
    string? Note = null);

public sealed record BrokerTransferInput(
    string Direction,
    decimal Amount,
    DateOnly Date,
    Guid? PaymentMethodId = null,
    string? Note = null);

public sealed record CreateBrokerPartInput(
    int Kind,
    string Name,
    string? Color = null,
    decimal Value = 0m,
    int? SubjectType = null,
    Guid? SubjectId = null);

public sealed record UpdateBrokerPartInput(
    string Name,
    string? Color = null,
    int? Kind = null,
    int? SubjectType = null,
    Guid? SubjectId = null);

public sealed record BrokerPartValueItem(
    Guid PartId,
    decimal Value);

public sealed record UpdateBrokerPartValuesInput(
    List<BrokerPartValueItem> Parts);

public sealed record BrokerPartTargetItem(
    string BucketKey,
    string Label,
    decimal TargetPercent,
    decimal CurrentPercent = 0m,
    string? Color = null);

public sealed record SaveBrokerPartTargetsInput(
    List<BrokerPartTargetItem> Targets);

public sealed record MergeBrokerInput(
    Guid TargetBrokerId);
