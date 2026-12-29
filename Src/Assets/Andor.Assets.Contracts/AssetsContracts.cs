namespace Andor.Assets.Contracts;

public sealed record AssetDetailField(string Label, string Value);

public sealed record AssetNoteInput(DateOnly Date, string Text);

public sealed record AssetNoteOutput(Guid Id, Guid UserId, DateOnly Date, string Text, DateTime CreatedAt);

public sealed record AssetAppearanceInput(
    string? Color = null,
    byte? CoverScene = null,
    byte? Priority = null,
    bool? IsFavorite = null,
    Guid? ResponsibleUserId = null,
    bool ClearResponsible = false);

public sealed record AssetInput(
    string Name,
    int Type,
    string? Subtype,
    decimal CurrentValue,
    DateOnly ValueDate,
    decimal? MonthlyReturnRate,
    int Liquidity,
    string? Institution,
    decimal? PurchaseValue,
    DateOnly? PurchaseDate,
    bool HasDebt,
    decimal? DebtBalance,
    decimal? DebtMonthlyPayment,
    DateOnly? DebtEndDate,
    string? Notes,
    string? TemplateKey = null,
    string? Color = null,
    byte? CoverScene = null,
    byte? Priority = null,
    bool? IsFavorite = null,
    Guid? ResponsibleUserId = null,
    string? Currency = null,
    List<AssetDetailField>? Details = null);

public sealed record AssetValuationInput(DateOnly Date, decimal Value);

public sealed record AssetValuationOutput(Guid Id, DateOnly Date, decimal Value, DateTime CreatedAt);

public sealed record AssetAttachmentOutput(
    Guid Id,
    int Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTime UploadedAt);

public sealed record AssetDocumentExtractionOutput(
    string DocumentKind,
    string? Institution,
    decimal? RequestedAmount,
    decimal? TotalFinancedAmount,
    decimal? TotalPayableAmount,
    decimal? MonthlyPayment,
    int? InstallmentCount,
    decimal? InterestRateTan,
    decimal? InterestRateTaeg,
    DateOnly? IssueDate,
    DateOnly? EstimatedEndDate,
    decimal? PurchaseValue,
    string? SummaryNotes);

public sealed record AssetOutput(
    Guid Id,
    Guid AccountId,
    string Name,
    int Type,
    string? Subtype,
    decimal CurrentValue,
    DateOnly ValueDate,
    decimal EstimatedValue,
    decimal NetValue,
    decimal YearContributions,
    int MovementCount,
    decimal? MonthlyReturnRate,
    int Liquidity,
    string? Institution,
    decimal? PurchaseValue,
    DateOnly? PurchaseDate,
    bool HasDebt,
    decimal? DebtBalance,
    decimal? DebtMonthlyPayment,
    DateOnly? DebtEndDate,
    string? Notes,
    bool Archived,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<AssetValuationOutput> Valuations,
    decimal? EffectiveDebtBalance = null,
    decimal YearExpenses = 0m,
    decimal AcquisitionTotal = 0m,
    decimal LoanDisbursementTotal = 0m,
    List<AssetAttachmentOutput>? Attachments = null,
    string? TemplateKey = null,
    string? Color = null,
    byte CoverScene = 0,
    bool HasCover = false,
    byte Priority = 3,
    bool IsFavorite = false,
    Guid? ResponsibleUserId = null,
    string? Currency = null,
    List<AssetDetailField>? Details = null,
    List<AssetNoteOutput>? AssetNotes = null);

public sealed record AssetsLiquiditySummary(decimal Daily, decimal Days30, decimal Locked, decimal Illiquid);

public sealed record AssetsListOutput(
    decimal TotalGross,
    decimal TotalDebt,
    decimal TotalNet,
    decimal TotalYearContributions,
    AssetsLiquiditySummary Liquidity,
    int ActiveCount,
    int? ActiveLimit,
    List<AssetOutput> Items);

public sealed record AssetsBatchInput(List<Guid> Ids);

public sealed record AssetBatchItemOutput(
    Guid Id,
    string Name,
    int Type,
    decimal CurrentValue,
    decimal EstimatedValue,
    decimal NetValue,
    decimal? DebtBalance,
    bool Archived);

public sealed record AssetsUsageOutput(int ActiveCount);
