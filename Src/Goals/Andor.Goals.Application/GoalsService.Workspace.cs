using Andor.Foundation.Contracts.Results;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;

namespace Andor.Goals.Application;

public sealed partial class GoalsService
{
    public async Task<ApplicationResult<ProjectWorkspaceOutput>> GetWorkspaceAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<ProjectWorkspaceOutput>();
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<ProjectWorkspaceOutput>();
        }

        var quotes = await repository.GetQuotesAsync(accountId, goalId, ct);
        var itinerary = await repository.GetItineraryAsync(accountId, goalId, ct);
        var checklist = await repository.GetChecklistAsync(accountId, goalId, ct);

        return ApplicationResult<ProjectWorkspaceOutput>.Success(Data: new ProjectWorkspaceOutput(
            quotes.Select(MapQuote).ToList(),
            itinerary.Select(MapItinerary).ToList(),
            checklist.Select(MapChecklist).ToList()));
    }

    public async Task<ApplicationResult<ProjectQuoteOutput>> AddQuoteAsync(
        Guid accountId, Guid goalId, UpsertProjectQuoteRequest request, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<ProjectQuoteOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var (result, quote) = ProjectQuote.Create(goalId, accountId, ToQuoteDetails(request), utcNow);
        if (result.IsFailure || quote is null)
        {
            return MapValidationFailure<ProjectQuoteOutput>(result);
        }

        await repository.AddQuoteAsync(quote, ct);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<ProjectQuoteOutput>.Success(Data: MapQuote(quote));
    }

    public async Task<ApplicationResult<ProjectQuoteOutput>> UpdateQuoteAsync(
        Guid accountId, Guid goalId, Guid quoteId, UpsertProjectQuoteRequest request, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<ProjectQuoteOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var quote = await repository.GetQuoteAsync(accountId, goalId, quoteId, ct);
        if (quote is null)
        {
            return NotFoundItem<ProjectQuoteOutput>(GoalErrorCode.QuoteNotFound, "Quote not found.", "quoteId");
        }

        var result = quote.Update(ToQuoteDetails(request), timeProvider.GetUtcNow().UtcDateTime);
        if (result.IsFailure)
        {
            return MapValidationFailure<ProjectQuoteOutput>(result);
        }

        await repository.SaveChangesAsync(ct);
        return ApplicationResult<ProjectQuoteOutput>.Success(Data: MapQuote(quote));
    }

    public async Task<ApplicationResult<ProjectQuoteOutput>> SelectQuoteAsync(
        Guid accountId, Guid goalId, Guid quoteId, SelectProjectQuoteRequest? request, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<ProjectQuoteOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var allQuotes = await repository.GetQuotesAsync(accountId, goalId, ct);
        var chosen = allQuotes.FirstOrDefault(q => q.Id == quoteId);
        if (chosen is null)
        {
            return NotFoundItem<ProjectQuoteOutput>(GoalErrorCode.QuoteNotFound, "Quote not found.", "quoteId");
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var sibling in allQuotes.Where(q =>
            q.Id != chosen.Id
            && string.Equals(q.GroupName, chosen.GroupName, StringComparison.OrdinalIgnoreCase)
            && q.Status != QuoteStatus.Rejected))
        {
            sibling.Reject(utcNow);
        }

        chosen.Select(request?.LinkedTaskId, request?.BookingCode, utcNow);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<ProjectQuoteOutput>.Success(Data: MapQuote(chosen));
    }

    public async Task<ApplicationResult<object?>> DeleteQuoteAsync(Guid accountId, Guid goalId, Guid quoteId, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<object?>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var quote = await repository.GetQuoteAsync(accountId, goalId, quoteId, ct);
        if (quote is null)
        {
            return NotFoundItem<object?>(GoalErrorCode.QuoteNotFound, "Quote not found.", "quoteId");
        }

        repository.RemoveQuote(quote);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<object?>.Success();
    }

    public async Task<ApplicationResult<TripItineraryItemOutput>> AddItineraryItemAsync(
        Guid accountId, Guid goalId, UpsertTripItineraryItemRequest request, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<TripItineraryItemOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var (result, item) = TripItineraryItem.Create(goalId, accountId, ToItineraryDetails(request), timeProvider.GetUtcNow().UtcDateTime);
        if (result.IsFailure || item is null)
        {
            return MapValidationFailure<TripItineraryItemOutput>(result);
        }

        await repository.AddItineraryItemAsync(item, ct);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<TripItineraryItemOutput>.Success(Data: MapItinerary(item));
    }

    public async Task<ApplicationResult<TripItineraryItemOutput>> UpdateItineraryItemAsync(
        Guid accountId, Guid goalId, Guid itemId, UpsertTripItineraryItemRequest request, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<TripItineraryItemOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var item = await repository.GetItineraryItemAsync(accountId, goalId, itemId, ct);
        if (item is null)
        {
            return NotFoundItem<TripItineraryItemOutput>(GoalErrorCode.ItineraryItemNotFound, "Itinerary item not found.", "itemId");
        }

        var result = item.Update(ToItineraryDetails(request), timeProvider.GetUtcNow().UtcDateTime);
        if (result.IsFailure)
        {
            return MapValidationFailure<TripItineraryItemOutput>(result);
        }

        await repository.SaveChangesAsync(ct);
        return ApplicationResult<TripItineraryItemOutput>.Success(Data: MapItinerary(item));
    }

    public async Task<ApplicationResult<object?>> DeleteItineraryItemAsync(Guid accountId, Guid goalId, Guid itemId, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<object?>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var item = await repository.GetItineraryItemAsync(accountId, goalId, itemId, ct);
        if (item is null)
        {
            return NotFoundItem<object?>(GoalErrorCode.ItineraryItemNotFound, "Itinerary item not found.", "itemId");
        }

        repository.RemoveItineraryItem(item);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<object?>.Success();
    }

    public async Task<ApplicationResult<ProjectChecklistItemOutput>> AddChecklistItemAsync(
        Guid accountId, Guid goalId, UpsertProjectChecklistItemRequest request, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<ProjectChecklistItemOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var (result, item) = ProjectChecklistItem.Create(goalId, accountId, ToChecklistDetails(request), timeProvider.GetUtcNow().UtcDateTime);
        if (result.IsFailure || item is null)
        {
            return MapValidationFailure<ProjectChecklistItemOutput>(result);
        }

        await repository.AddChecklistItemAsync(item, ct);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<ProjectChecklistItemOutput>.Success(Data: MapChecklist(item));
    }

    public async Task<ApplicationResult<ProjectChecklistItemOutput>> UpdateChecklistItemAsync(
        Guid accountId, Guid goalId, Guid itemId, UpsertProjectChecklistItemRequest request, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<ProjectChecklistItemOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var item = await repository.GetChecklistItemAsync(accountId, goalId, itemId, ct);
        if (item is null)
        {
            return NotFoundItem<ProjectChecklistItemOutput>(GoalErrorCode.ChecklistItemNotFound, "Checklist item not found.", "itemId");
        }

        var result = item.Update(ToChecklistDetails(request), timeProvider.GetUtcNow().UtcDateTime);
        if (result.IsFailure)
        {
            return MapValidationFailure<ProjectChecklistItemOutput>(result);
        }

        await repository.SaveChangesAsync(ct);
        return ApplicationResult<ProjectChecklistItemOutput>.Success(Data: MapChecklist(item));
    }

    public async Task<ApplicationResult<ProjectChecklistItemOutput>> ToggleChecklistItemAsync(
        Guid accountId, Guid goalId, Guid itemId, bool isDone, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<ProjectChecklistItemOutput>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var item = await repository.GetChecklistItemAsync(accountId, goalId, itemId, ct);
        if (item is null)
        {
            return NotFoundItem<ProjectChecklistItemOutput>(GoalErrorCode.ChecklistItemNotFound, "Checklist item not found.", "itemId");
        }

        item.SetDone(isDone, timeProvider.GetUtcNow().UtcDateTime);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<ProjectChecklistItemOutput>.Success(Data: MapChecklist(item));
    }

    public async Task<ApplicationResult<object?>> DeleteChecklistItemAsync(Guid accountId, Guid goalId, Guid itemId, CancellationToken ct)
    {
        var (goal, error) = await RequireEditableGoalAsync<object?>(accountId, goalId, ct);
        if (goal is null)
        {
            return error!;
        }

        var item = await repository.GetChecklistItemAsync(accountId, goalId, itemId, ct);
        if (item is null)
        {
            return NotFoundItem<object?>(GoalErrorCode.ChecklistItemNotFound, "Checklist item not found.", "itemId");
        }

        repository.RemoveChecklistItem(item);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<object?>.Success();
    }

    private async Task<(Goal? Goal, ApplicationResult<T>? Error)> RequireEditableGoalAsync<T>(
        Guid accountId, Guid goalId, CancellationToken ct) where T : class?
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return (null, Forbidden<T>());
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return (null, NotFound<T>());
        }

        return (goal, null);
    }

    private static ApplicationResult<T> NotFoundItem<T>(Andor.Domain.Common.ValuesObjects.DomainErrorCode code, string message, string field)
        where T : class?
        => ApplicationResult<T>.Failure([new ErrorModel((int)code, message, field)]);

    private static ProjectQuoteDetails ToQuoteDetails(UpsertProjectQuoteRequest r)
        => new(r.GroupName, (QuoteCategory)r.Category, r.Provider, r.Title, r.Amount, r.Currency, r.ConvertedAmount,
            (QuoteStatus)r.Status, r.Url, r.CancellationUntil, r.Pros, r.Cons, r.BookingCode, r.MetadataJson, r.LinkedTaskId);

    private static TripItineraryItemDetails ToItineraryDetails(UpsertTripItineraryItemRequest r)
        => new(r.DayNumber, (ItineraryTimeSlot)r.TimeSlot, r.StartTime, r.SortOrder, (ItineraryKind)r.Kind, r.Title,
            r.LocationName, r.MapUrl, r.Notes, r.EstimatedAmount, r.Currency, (ItineraryBookingStatus)r.BookingStatus,
            r.BookingCode, r.LinkedQuoteId, r.LinkedTaskId);

    private static ProjectChecklistItemDetails ToChecklistDetails(UpsertProjectChecklistItemRequest r)
        => new((ChecklistCategory)r.Category, r.Title, r.AssigneeName, r.IsDone, r.SortOrder);

    private static ProjectQuoteOutput MapQuote(ProjectQuote q)
        => new(q.Id, q.GoalId, q.GroupName, (int)q.Category, q.Provider, q.Title, q.Amount, q.Currency, q.ConvertedAmount,
            (int)q.Status, q.Url, q.CancellationUntil, q.Pros, q.Cons, q.BookingCode, q.MetadataJson, q.LinkedTaskId,
            q.CreatedAt, q.UpdatedAt);

    private static TripItineraryItemOutput MapItinerary(TripItineraryItem i)
        => new(i.Id, i.GoalId, i.DayNumber, (int)i.TimeSlot, i.StartTime, i.SortOrder, (int)i.Kind, i.Title,
            i.LocationName, i.MapUrl, i.Notes, i.EstimatedAmount, i.Currency, (int)i.BookingStatus, i.BookingCode,
            i.LinkedQuoteId, i.LinkedTaskId, i.CreatedAt, i.UpdatedAt);

    private static ProjectChecklistItemOutput MapChecklist(ProjectChecklistItem c)
        => new(c.Id, c.GoalId, (int)c.Category, c.Title, c.AssigneeName, c.IsDone, c.SortOrder, c.CreatedAt, c.UpdatedAt);
}
