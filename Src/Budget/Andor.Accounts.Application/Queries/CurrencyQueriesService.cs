using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Queries;

public interface ICurrencyQueriesService
{
    /// <summary>The currencies that exist in this module's database: their ids are the ones update-details accepts.</summary>
    Task<ApplicationResult<List<CurrencyOutput>>> GetAllAsync(CancellationToken cancellationToken);
}

public sealed class CurrencyQueriesService(ICommandsCurrencyRepository currencies) : ICurrencyQueriesService
{
    public async Task<ApplicationResult<List<CurrencyOutput>>> GetAllAsync(CancellationToken cancellationToken)
    {
        var list = (await currencies.GetAllAsync(cancellationToken))
            .Select(c => new CurrencyOutput(c.Id.ToString(), c.Name.Value ?? string.Empty, c.Iso, c.Symbol))
            .ToList();

        return ApplicationResult<List<CurrencyOutput>>.Success(Data: list);
    }
}
