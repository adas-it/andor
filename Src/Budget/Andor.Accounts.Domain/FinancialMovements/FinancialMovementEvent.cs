using System.Globalization;
using System.Text.Json;
using Andor.Accounts.Domain.Accounts.DomainEvents;

namespace Andor.Accounts.Domain.FinancialMovements;

public enum MovementEventAction
{
    Created = 1,
    Edited = 2,
    StatusChanged = 3,
    AttachmentAdded = 4,
    AttachmentRemoved = 5,
    Deleted = 6,
    Restored = 7,
    Reverted = 8,
}

/// <summary>The <c>originDetail</c> values the system writes in the history.</summary>
public static class FinancialMovementOriginDetails
{
    /// <summary>Larito, the personal assistant, marked a planned movement as realized on its day.</summary>
    public const string Larito = "larito";

    /// <summary>A change asked to Larito in the chat and confirmed by the person.</summary>
    public const string LaritoChat = "larito_chat";

    /// <summary>A change made by the person's Claude, over MCP.</summary>
    public const string Claude = "claude";

    /// <summary>Future planned movements discarded when the repetition rule changed into a new series.</summary>
    public const string RecurrenceChanged = "recurrence_changed";
}

public enum MovementEventOrigin
{
    Web = 1,
    Mobile = 2,
    System = 3,
    PdfImportAi = 4,
    SpreadsheetImport = 5,
    Recurrence = 6,
}

/// <summary>One changed field: displayable values (names at the time) and ids.</summary>
public sealed record MovementDiff(string Field, string? From, string? To, string? FromId = null, string? ToId = null);

public sealed record MovementLineState(Guid SubCategoryId, string? SubCategory, string? Category, decimal Value, string? Description);

/// <summary>Displayable state of a movement, kept in the history (also used to revert an edit).</summary>
public sealed record MovementState(
    DateTime Date,
    string Name,
    string? Description,
    decimal Value,
    int Status,
    Guid? SubCategoryId,
    string? SubCategory,
    Guid? CategoryId,
    string? Category,
    IReadOnlyList<MovementLineState> Lines,
    Guid PaymentMethodId,
    string? PaymentMethod,
    Guid? InvoiceCardId,
    int? InvoiceYear,
    int? InvoiceMonth,
    int Type = 0,
    TransferKind? TransferKind = null,
    decimal? DiscountValue = null,
    DiscountKind? DiscountKind = null,
    DateOnly? DiscountExpectedAt = null,
    bool DiscountOnInvoice = false,
    Guid? RecurrenceId = null,
    DateOnly? RecurrenceDate = null)
{
    /// <summary>The <c>transferKind</c> value of the history and the API.</summary>
    public static string TransferKindCode(TransferKind kind) => kind switch
    {
        FinancialMovements.TransferKind.CardCashAdvance => "card_cash_advance",
        FinancialMovements.TransferKind.InvestmentDeposit => "investment_deposit",
        FinancialMovements.TransferKind.InvestmentWithdrawal => "investment_withdrawal",
        _ => kind.ToString(),
    };

    /// <summary>The fee created with a card cash advance, in the advance's creation event.</summary>
    public static MovementDiff FeeDiff(decimal value) => new("fee", null, Money(value));

    public static MovementState Of(FinancialMovement m) => new(
        m.Date,
        m.Name,
        m.Description,
        m.Value,
        m.Status.Key,
        m.SubCategoryId?.Value,
        m.SubCategory?.Name?.Value,
        m.SubCategory?.CategoryId.Value,
        m.SubCategory?.Category?.Name?.Value,
        m.Lines.OrderBy(x => x.Order)
            .Select(x => new MovementLineState(x.SubCategoryId.Value, x.SubCategory?.Name?.Value, x.SubCategory?.Category?.Name?.Value,
                x.Value, x.Description))
            .ToList(),
        m.PaymentMethodId.Value,
        m.PaymentMethod?.Name?.Value,
        m.InvoiceCardId?.Value,
        m.InvoiceYear,
        m.InvoiceMonth,
        m.Type.Key,
        m.TransferKind,
        m.Discount?.Value,
        m.Discount?.Kind,
        m.Discount?.ExpectedAt,
        m.Discount?.OnInvoice ?? false,
        m.RecurrenceId,
        m.RecurrenceDate);

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private string LinesText() => string.Join("; ", Lines.Select(l => $"{l.SubCategory} {Money(l.Value)}"));

    private string? InvoiceText() => InvoiceYear is { } y && InvoiceMonth is { } mo ? $"{y:0000}-{mo:00}" : null;

    /// <summary>The discount of this state; null without one (also in histories written before discounts existed).</summary>
    public MovementDiscount? Discount()
        => DiscountValue is { } value && DiscountKind is { } kind ? new MovementDiscount(value, kind, DiscountExpectedAt, DiscountOnInvoice) : null;

    private static string? DiscountText(MovementState? state)
    {
        if (state?.Discount() is not { } discount)
        {
            return null;
        }

        var text = $"{Money(discount.Value)} {MovementDiscount.CodeOf(discount.Kind)}";
        var destination = discount.OnInvoice ? " invoice" : string.Empty;
        return discount.ExpectedAt is { } day
            ? $"{text} {day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{destination}"
            : text;
    }

    private static string? LinesOf(MovementState? state) => state is null || state.Lines.Count == 0 ? null : state.LinesText();

    /// <summary>Field-by-field differences, in the order of the history table.</summary>
    public static IReadOnlyList<MovementDiff> Diff(MovementState? before, MovementState after)
    {
        var diffs = new List<MovementDiff>();
        void Add(string field, string? from, string? to, string? fromId = null, string? toId = null)
        {
            if (before is null || from != to || fromId != toId)
            {
                diffs.Add(new MovementDiff(field, before is null ? null : from, to, before is null ? null : fromId, toId));
            }
        }

        Add("value", before is null ? null : Money(before.Value), Money(after.Value));
        // Only when there is or was one: most movements have no discount.
        if (DiscountText(before) is not null || DiscountText(after) is not null)
        {
            Add("discount", DiscountText(before), DiscountText(after));
        }

        Add("name", before?.Name, after.Name);
        Add("description", before?.Description, after.Description);
        Add("date", before?.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), after.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("category", before?.Category, after.Category, before?.CategoryId?.ToString(), after.CategoryId?.ToString());
        Add("subCategory", before?.SubCategory, after.SubCategory, before?.SubCategoryId?.ToString(), after.SubCategoryId?.ToString());
        Add("lines", LinesOf(before), LinesOf(after));
        Add("paymentMethod", before?.PaymentMethod, after.PaymentMethod, before?.PaymentMethodId.ToString(), after.PaymentMethodId.ToString());
        Add("invoice", before?.InvoiceText(), after.InvoiceText());
        Add("status", before?.Status.ToString(CultureInfo.InvariantCulture), after.Status.ToString(CultureInfo.InvariantCulture));

        // The type of a transfer is written on creation (it never changes afterwards).
        if (before is null && after.TransferKind is { } kind)
        {
            diffs.Add(new MovementDiff("type", null, MovementTypes.MovementType.Transfer.Name));
            diffs.Add(new MovementDiff("transferKind", null, TransferKindCode(kind)));
        }

        // On creation only the filled fields are worth showing.
        return before is null ? diffs.Where(d => d.To != null).ToList() : diffs;
    }
}

/// <summary>
/// Append-only history of a movement, written by the consumer of the change's event. Nobody edits or deletes it
/// (it goes away only with the movement, when the trash is purged).
/// </summary>
public class FinancialMovementEvent
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Guid Id { get; private set; }
    public Guid FinancialMovementId { get; private set; }
    public Guid AccountId { get; private set; }

    /// <summary>Null = the system (e.g. status set by an attached receipt).</summary>
    public Guid? ActorUserId { get; private set; }

    public MovementEventAction Action { get; private set; }
    public MovementEventOrigin Origin { get; private set; }
    public string? OriginDetail { get; private set; }
    public string DiffsJson { get; private set; } = "[]";
    public string? FileName { get; private set; }
    public Guid? RevertOfEventId { get; private set; }

    /// <summary>Edits only: the state before, to restore it.</summary>
    public string? BeforeJson { get; private set; }

    public DateTime OccurredAt { get; private set; }

    protected FinancialMovementEvent()
    {
    }

    public IReadOnlyList<MovementDiff> Diffs => JsonSerializer.Deserialize<List<MovementDiff>>(DiffsJson, Json) ?? [];

    public MovementState? Before => BeforeJson is null ? null : JsonSerializer.Deserialize<MovementState>(BeforeJson, Json);

    public static FinancialMovementEvent New(
        FinancialMovement movement,
        MovementEventAction action,
        Guid? actorUserId,
        MovementEventOrigin origin,
        DateTime occurredAt,
        IReadOnlyList<MovementDiff>? diffs = null,
        string? originDetail = null,
        string? fileName = null,
        Guid? revertOfEventId = null,
        MovementState? before = null)
        => new()
        {
            Id = Guid.NewGuid(),
            FinancialMovementId = movement.Id.Value,
            AccountId = movement.AccountId.Value,
            ActorUserId = actorUserId,
            Action = action,
            Origin = origin,
            OriginDetail = originDetail,
            DiffsJson = JsonSerializer.Serialize(diffs ?? [], Json),
            FileName = fileName,
            RevertOfEventId = revertOfEventId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, Json),
            OccurredAt = occurredAt,
        };

    /// <summary>The row of the entry a domain event carried (same id: a redelivery is recognised).</summary>
    public static FinancialMovementEvent From(Guid accountId, Guid movementId, MovementHistoryEntry entry)
        => new()
        {
            Id = entry.Id,
            FinancialMovementId = movementId,
            AccountId = accountId,
            ActorUserId = entry.ActorUserId,
            Action = entry.Action,
            Origin = entry.Origin,
            OriginDetail = entry.OriginDetail,
            DiffsJson = JsonSerializer.Serialize(entry.Diffs, Json),
            FileName = entry.FileName,
            RevertOfEventId = entry.RevertOfEventId,
            BeforeJson = entry.Before is null ? null : JsonSerializer.Serialize(entry.Before, Json),
            OccurredAt = entry.OccurredAt,
        };

    public static MovementEventOrigin OriginOf(MovementOrigin origin, bool mobile = false) => origin switch
    {
        MovementOrigin.Recurrence => MovementEventOrigin.Recurrence,
        MovementOrigin.SpreadsheetImport => MovementEventOrigin.SpreadsheetImport,
        MovementOrigin.PdfImportAi => MovementEventOrigin.PdfImportAi,
        MovementOrigin.System => MovementEventOrigin.System,
        MovementOrigin.Mobile => MovementEventOrigin.Mobile,
        _ => mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web,
    };
}
