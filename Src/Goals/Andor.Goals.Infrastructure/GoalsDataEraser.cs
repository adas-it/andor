using Andor.Goals.Application;
using Microsoft.EntityFrameworkCore;

namespace Andor.Goals.Infrastructure;

public sealed class GoalsDataEraser(GoalsContext context, IGoalCoverStorage? coverStorage = null) : IGoalsDataEraser
{
    public async Task EraseAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var goals = await context.Goals
            .AsSplitQuery()
            .Include(x => x.FundingAssets)
            .Include(x => x.NotesList)
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

        if (coverStorage is not null)
        {
            foreach (var goal in goals.Where(g => !string.IsNullOrWhiteSpace(g.CoverBlobName)))
            {
                await coverStorage.DeleteAsync(goal.CoverBlobName!, cancellationToken);
            }
        }

        var quotes = await context.ProjectQuotes.Where(x => x.AccountId == accountId).ToListAsync(cancellationToken);
        var itinerary = await context.TripItineraryItems.Where(x => x.AccountId == accountId).ToListAsync(cancellationToken);
        var checklist = await context.ProjectChecklistItems.Where(x => x.AccountId == accountId).ToListAsync(cancellationToken);

        context.ProjectQuotes.RemoveRange(quotes);
        context.TripItineraryItems.RemoveRange(itinerary);
        context.ProjectChecklistItems.RemoveRange(checklist);
        context.Goals.RemoveRange(goals);
        _ = await context.SaveChangesAsync(cancellationToken);
    }
}
