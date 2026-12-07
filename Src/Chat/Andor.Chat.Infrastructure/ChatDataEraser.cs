using Andor.Chat.Application;
using Microsoft.EntityFrameworkCore;

namespace Andor.Chat.Infrastructure;

public sealed class ChatDataEraser(ChatContext context) : IChatDataEraser
{
    public async Task EraseAsync(Guid accountId, CancellationToken cancellationToken)
    {
        context.Messages.RemoveRange(await context.Messages.Where(x => x.AccountId == accountId).ToListAsync(cancellationToken));
        context.Topics.RemoveRange(await context.Topics.Where(x => x.AccountId == accountId).ToListAsync(cancellationToken));
        context.ReadStates.RemoveRange(await context.ReadStates.Where(x => x.AccountId == accountId).ToListAsync(cancellationToken));
        _ = await context.SaveChangesAsync(cancellationToken);
    }
}
