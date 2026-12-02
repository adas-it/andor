using Andor.Accounts.Application.Queries;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class MovementAttachmentsReader(AccountsContext context) : IMovementAttachmentsReader
{
    public async Task<IReadOnlyDictionary<Guid, List<MovementAttachmentOutput>>> ListAsync(IReadOnlyCollection<Guid> movementIds,
        CancellationToken cancellationToken)
    {
        if (movementIds.Count == 0)
        {
            return new Dictionary<Guid, List<MovementAttachmentOutput>>();
        }

        var rows = await context.Set<FinancialMovementAttachment>().AsNoTracking()
            .Where(x => movementIds.Contains(x.FinancialMovementId))
            .OrderBy(x => x.UploadedAt)
            .ToListAsync(cancellationToken);

        return rows.GroupBy(x => x.FinancialMovementId).ToDictionary(g => g.Key, g => g
            .Select(x => new MovementAttachmentOutput(x.Id.ToString(), FinancialMovementAttachment.KindCode(x.Kind), x.FileName, x.ContentType,
                x.SizeBytes))
            .ToList());
    }
}
