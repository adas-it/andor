using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;

namespace Andor.Communications.Application.NotificationTypes;

public class NotificationTypeQueriesService(
    ICommandsNotificationTypeRepository repository,
    TimeProvider timeProvider) : INotificationTypeQueriesService
{
    public async Task<ApplicationResult<IReadOnlyList<NotificationTypeSummaryOutput>?>> ListAsync(
        CancellationToken cancellationToken)
    {
        var types = await repository.ListAsync(cancellationToken);
        return ApplicationResult<IReadOnlyList<NotificationTypeSummaryOutput>?>.Success(
            Data: types.OrderBy(t => t.Key).Select(t => t.ToSummaryOutput()).ToList());
    }

    public async Task<ApplicationResult<NotificationTypeOutput?>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationTypeOutput?>.Success();
        var type = await repository.GetByIdAsync(NotificationTypeId.Load(id), cancellationToken);
        if (type is null)
        {
            return response.AddError(NotificationErrors.TypeNotFound());
        }

        return response.SetData(type.ToOutput(timeProvider.GetUtcNow().UtcDateTime));
    }

    public async Task<ApplicationResult<NotificationTypeEditorOutput?>> GetEditorAsync(
        Guid id, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationTypeEditorOutput?>.Success();
        var type = await repository.GetByIdAsync(NotificationTypeId.Load(id), cancellationToken);
        return type is null
            ? response.AddError(NotificationErrors.TypeNotFound())
            : response.SetData(type.ToEditorOutput());
    }

    public IReadOnlyList<NotificationChannelOutput> GetCategories()
        => Enumerable.Range(1, 20)
            .Select(NotificationCategory.FromKey)
            .Where(c => c is not null && c != NotificationCategory.Undefined)
            .Select(c => new NotificationChannelOutput(c!.Key, c.Name))
            .ToList();

    public IReadOnlyList<NotificationChannelOutput> GetChannels()
        => NotificationChannel.Supported.Select(c => new NotificationChannelOutput(c.Key, c.Name)).ToList();
}
