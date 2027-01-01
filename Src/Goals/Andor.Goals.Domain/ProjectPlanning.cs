using System.Text.RegularExpressions;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Goals.Domain;

public enum QuoteCategory
{
    Other = 1,
    Flight = 2,
    Lodging = 3,
    CarRental = 4,
    Transport = 5,
    Activity = 6,
    Insurance = 7
}

public enum QuoteStatus
{
    Researching = 1,
    Shortlisted = 2,
    Selected = 3,
    Rejected = 4
}

public enum ItineraryTimeSlot
{
    AllDay = 1,
    Morning = 2,
    Afternoon = 3,
    Evening = 4
}

public enum ItineraryKind
{
    Activity = 1,
    Food = 2,
    Transport = 3,
    Lodging = 4,
    Flight = 5,
    CarRental = 6,
    FreeTime = 7
}

public enum ItineraryBookingStatus
{
    Idea = 1,
    Planned = 2,
    Booked = 3
}

public enum ChecklistCategory
{
    Documents = 1,
    Clothing = 2,
    Electronics = 3,
    Health = 4,
    HomeAndPet = 5,
    Other = 6
}

public sealed record ProjectQuoteDetails(
    string GroupName,
    QuoteCategory Category,
    string Provider,
    string Title,
    decimal Amount,
    string? Currency = null,
    decimal? ConvertedAmount = null,
    QuoteStatus Status = QuoteStatus.Researching,
    string? Url = null,
    DateOnly? CancellationUntil = null,
    string? Pros = null,
    string? Cons = null,
    string? BookingCode = null,
    string? MetadataJson = null,
    Guid? LinkedTaskId = null);

public sealed class ProjectQuote
{
    private ProjectQuote()
    {
    }

    private ProjectQuote(Guid id, Guid goalId, Guid accountId, ProjectQuoteDetails details, DateTime utcNow)
    {
        Id = id;
        GoalId = goalId;
        AccountId = accountId;
        Apply(details);
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid GoalId { get; private set; }
    public Guid AccountId { get; private set; }
    public string GroupName { get; private set; } = string.Empty;
    public QuoteCategory Category { get; private set; } = QuoteCategory.Other;
    public string Provider { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string? Currency { get; private set; }
    public decimal? ConvertedAmount { get; private set; }
    public QuoteStatus Status { get; private set; } = QuoteStatus.Researching;
    public string? Url { get; private set; }
    public DateOnly? CancellationUntil { get; private set; }
    public string? Pros { get; private set; }
    public string? Cons { get; private set; }
    public string? BookingCode { get; private set; }
    public string? MetadataJson { get; private set; }
    public Guid? LinkedTaskId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public decimal EffectiveAmount => ConvertedAmount ?? Amount;

    public static (DomainResult Result, ProjectQuote? Quote) Create(Guid goalId, Guid accountId, ProjectQuoteDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return (validation, null);
        }

        return (DomainResult.Success(), new ProjectQuote(Guid.NewGuid(), goalId, accountId, details, utcNow));
    }

    public DomainResult Update(ProjectQuoteDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return validation;
        }

        Apply(details);
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void Select(Guid? linkedTaskId, string? bookingCode, DateTime utcNow)
    {
        Status = QuoteStatus.Selected;
        if (linkedTaskId.HasValue)
        {
            LinkedTaskId = linkedTaskId.Value == Guid.Empty ? null : linkedTaskId.Value;
        }

        if (bookingCode is not null)
        {
            BookingCode = TrimOrNull(bookingCode, 80);
        }

        UpdatedAt = utcNow;
    }

    public void Reject(DateTime utcNow)
    {
        Status = QuoteStatus.Rejected;
        UpdatedAt = utcNow;
    }

    private void Apply(ProjectQuoteDetails d)
    {
        GroupName = d.GroupName.Trim();
        Category = d.Category;
        Provider = d.Provider.Trim();
        Title = d.Title.Trim();
        Amount = d.Amount;
        Currency = string.IsNullOrWhiteSpace(d.Currency) ? null : d.Currency.Trim().ToUpperInvariant();
        ConvertedAmount = d.ConvertedAmount;
        Status = d.Status;
        Url = TrimOrNull(d.Url, 500);
        CancellationUntil = d.CancellationUntil;
        Pros = TrimOrNull(d.Pros, 500);
        Cons = TrimOrNull(d.Cons, 500);
        BookingCode = TrimOrNull(d.BookingCode, 80);
        MetadataJson = TrimOrNull(d.MetadataJson, 2000);
        LinkedTaskId = d.LinkedTaskId == Guid.Empty ? null : d.LinkedTaskId;
    }

    private static DomainResult Validate(ProjectQuoteDetails d)
    {
        var errors = new List<Notification>();
        if (string.IsNullOrWhiteSpace(d.GroupName) || d.GroupName.Trim().Length > 80)
        {
            errors.Add(new Notification("groupName", "Group name is required (<= 80 chars).", GoalErrorCode.InvalidQuote));
        }

        if (!Enum.IsDefined(d.Category))
        {
            errors.Add(new Notification("category", "Invalid quote category.", GoalErrorCode.InvalidQuote));
        }

        if (string.IsNullOrWhiteSpace(d.Provider) || d.Provider.Trim().Length > 120)
        {
            errors.Add(new Notification("provider", "Provider is required (<= 120 chars).", GoalErrorCode.InvalidQuote));
        }

        if (string.IsNullOrWhiteSpace(d.Title) || d.Title.Trim().Length > 160)
        {
            errors.Add(new Notification("title", "Title is required (<= 160 chars).", GoalErrorCode.InvalidQuote));
        }

        if (d.Amount < 0m)
        {
            errors.Add(new Notification("amount", "Amount cannot be negative.", GoalErrorCode.InvalidQuote));
        }

        if (d.ConvertedAmount is < 0m)
        {
            errors.Add(new Notification("convertedAmount", "Converted amount cannot be negative.", GoalErrorCode.InvalidQuote));
        }

        if (!string.IsNullOrWhiteSpace(d.Currency) && d.Currency.Trim().Length != 3)
        {
            errors.Add(new Notification("currency", "Currency must be a 3-letter ISO code.", GoalErrorCode.InvalidQuote));
        }

        if (!Enum.IsDefined(d.Status))
        {
            errors.Add(new Notification("status", "Invalid quote status.", GoalErrorCode.InvalidQuote));
        }

        if (!string.IsNullOrWhiteSpace(d.Url) && (!Uri.TryCreate(d.Url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            errors.Add(new Notification("url", "URL must be a valid http(s) address.", GoalErrorCode.InvalidQuote));
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }

    private static string? TrimOrNull(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}

public sealed record TripItineraryItemDetails(
    int? DayNumber,
    ItineraryTimeSlot TimeSlot,
    string? StartTime,
    int SortOrder,
    ItineraryKind Kind,
    string Title,
    string? LocationName = null,
    string? MapUrl = null,
    string? Notes = null,
    decimal? EstimatedAmount = null,
    string? Currency = null,
    ItineraryBookingStatus BookingStatus = ItineraryBookingStatus.Planned,
    string? BookingCode = null,
    Guid? LinkedQuoteId = null,
    Guid? LinkedTaskId = null);

public sealed partial class TripItineraryItem
{
    [GeneratedRegex("^([01][0-9]|2[0-3]):[0-5][0-9]$")]
    private static partial Regex TimeRegex();

    private TripItineraryItem()
    {
    }

    private TripItineraryItem(Guid id, Guid goalId, Guid accountId, TripItineraryItemDetails details, DateTime utcNow)
    {
        Id = id;
        GoalId = goalId;
        AccountId = accountId;
        Apply(details);
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid GoalId { get; private set; }
    public Guid AccountId { get; private set; }
    public int? DayNumber { get; private set; }
    public ItineraryTimeSlot TimeSlot { get; private set; } = ItineraryTimeSlot.Morning;
    public string? StartTime { get; private set; }
    public int SortOrder { get; private set; }
    public ItineraryKind Kind { get; private set; } = ItineraryKind.Activity;
    public string Title { get; private set; } = string.Empty;
    public string? LocationName { get; private set; }
    public string? MapUrl { get; private set; }
    public string? Notes { get; private set; }
    public decimal? EstimatedAmount { get; private set; }
    public string? Currency { get; private set; }
    public ItineraryBookingStatus BookingStatus { get; private set; } = ItineraryBookingStatus.Planned;
    public string? BookingCode { get; private set; }
    public Guid? LinkedQuoteId { get; private set; }
    public Guid? LinkedTaskId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public static (DomainResult Result, TripItineraryItem? Item) Create(Guid goalId, Guid accountId, TripItineraryItemDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return (validation, null);
        }

        return (DomainResult.Success(), new TripItineraryItem(Guid.NewGuid(), goalId, accountId, details, utcNow));
    }

    public DomainResult Update(TripItineraryItemDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return validation;
        }

        Apply(details);
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    private void Apply(TripItineraryItemDetails d)
    {
        DayNumber = d.DayNumber;
        TimeSlot = d.TimeSlot;
        StartTime = string.IsNullOrWhiteSpace(d.StartTime) ? null : d.StartTime.Trim();
        SortOrder = d.SortOrder;
        Kind = d.Kind;
        Title = d.Title.Trim();
        LocationName = TrimOrNull(d.LocationName, 160);
        MapUrl = TrimOrNull(d.MapUrl, 500);
        Notes = TrimOrNull(d.Notes, 1000);
        EstimatedAmount = d.EstimatedAmount;
        Currency = string.IsNullOrWhiteSpace(d.Currency) ? null : d.Currency.Trim().ToUpperInvariant();
        BookingStatus = d.BookingStatus;
        BookingCode = TrimOrNull(d.BookingCode, 80);
        LinkedQuoteId = d.LinkedQuoteId == Guid.Empty ? null : d.LinkedQuoteId;
        LinkedTaskId = d.LinkedTaskId == Guid.Empty ? null : d.LinkedTaskId;
    }

    private static DomainResult Validate(TripItineraryItemDetails d)
    {
        var errors = new List<Notification>();
        if (string.IsNullOrWhiteSpace(d.Title) || d.Title.Trim().Length > 160)
        {
            errors.Add(new Notification("title", "Title is required (<= 160 chars).", GoalErrorCode.InvalidItineraryItem));
        }

        if (d.DayNumber.HasValue && (d.DayNumber.Value < 1 || d.DayNumber.Value > 365))
        {
            errors.Add(new Notification("dayNumber", "Day number must be between 1 and 365.", GoalErrorCode.InvalidItineraryItem));
        }

        if (!Enum.IsDefined(d.TimeSlot))
        {
            errors.Add(new Notification("timeSlot", "Invalid time slot.", GoalErrorCode.InvalidItineraryItem));
        }

        if (!string.IsNullOrWhiteSpace(d.StartTime) && !TimeRegex().IsMatch(d.StartTime.Trim()))
        {
            errors.Add(new Notification("startTime", "Start time must use HH:mm format.", GoalErrorCode.InvalidItineraryItem));
        }

        if (!Enum.IsDefined(d.Kind))
        {
            errors.Add(new Notification("kind", "Invalid itinerary kind.", GoalErrorCode.InvalidItineraryItem));
        }

        if (!Enum.IsDefined(d.BookingStatus))
        {
            errors.Add(new Notification("bookingStatus", "Invalid booking status.", GoalErrorCode.InvalidItineraryItem));
        }

        if (d.EstimatedAmount is < 0m)
        {
            errors.Add(new Notification("estimatedAmount", "Estimated amount cannot be negative.", GoalErrorCode.InvalidItineraryItem));
        }

        if (!string.IsNullOrWhiteSpace(d.Currency) && d.Currency.Trim().Length != 3)
        {
            errors.Add(new Notification("currency", "Currency must be a 3-letter ISO code.", GoalErrorCode.InvalidItineraryItem));
        }

        if (!string.IsNullOrWhiteSpace(d.MapUrl) && (!Uri.TryCreate(d.MapUrl.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            errors.Add(new Notification("mapUrl", "Map URL must be a valid http(s) address.", GoalErrorCode.InvalidItineraryItem));
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }

    private static string? TrimOrNull(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}

public sealed record ProjectChecklistItemDetails(
    ChecklistCategory Category,
    string Title,
    string? AssigneeName = null,
    bool IsDone = false,
    int SortOrder = 0);

public sealed class ProjectChecklistItem
{
    private ProjectChecklistItem()
    {
    }

    private ProjectChecklistItem(Guid id, Guid goalId, Guid accountId, ProjectChecklistItemDetails details, DateTime utcNow)
    {
        Id = id;
        GoalId = goalId;
        AccountId = accountId;
        Apply(details);
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid GoalId { get; private set; }
    public Guid AccountId { get; private set; }
    public ChecklistCategory Category { get; private set; } = ChecklistCategory.Other;
    public string Title { get; private set; } = string.Empty;
    public string? AssigneeName { get; private set; }
    public bool IsDone { get; private set; }
    public int SortOrder { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public static (DomainResult Result, ProjectChecklistItem? Item) Create(Guid goalId, Guid accountId, ProjectChecklistItemDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return (validation, null);
        }

        return (DomainResult.Success(), new ProjectChecklistItem(Guid.NewGuid(), goalId, accountId, details, utcNow));
    }

    public DomainResult Update(ProjectChecklistItemDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return validation;
        }

        Apply(details);
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void SetDone(bool isDone, DateTime utcNow)
    {
        IsDone = isDone;
        UpdatedAt = utcNow;
    }

    private void Apply(ProjectChecklistItemDetails d)
    {
        Category = d.Category;
        Title = d.Title.Trim();
        AssigneeName = string.IsNullOrWhiteSpace(d.AssigneeName) ? null : d.AssigneeName.Trim();
        IsDone = d.IsDone;
        SortOrder = d.SortOrder;
    }

    private static DomainResult Validate(ProjectChecklistItemDetails d)
    {
        var errors = new List<Notification>();
        if (!Enum.IsDefined(d.Category))
        {
            errors.Add(new Notification("category", "Invalid checklist category.", GoalErrorCode.InvalidChecklistItem));
        }

        if (string.IsNullOrWhiteSpace(d.Title) || d.Title.Trim().Length > 160)
        {
            errors.Add(new Notification("title", "Title is required (<= 160 chars).", GoalErrorCode.InvalidChecklistItem));
        }

        if (!string.IsNullOrWhiteSpace(d.AssigneeName) && d.AssigneeName.Trim().Length > 80)
        {
            errors.Add(new Notification("assigneeName", "Assignee name must be at most 80 characters.", GoalErrorCode.InvalidChecklistItem));
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }
}
