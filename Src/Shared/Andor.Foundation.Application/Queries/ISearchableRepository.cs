namespace Andor.Foundation.Application.Queries;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S2436",
    Justification = "Entity, id and search input are the three things a searchable repository varies on.")]
public interface ISearchableRepository<TEntity, TEntityId, TSearchInput>
{
    Task<TEntity?> GetByIdAsync(TEntityId id, CancellationToken cancellationToken);

    Task<SearchOutput<TEntity>> SearchAsync(TSearchInput input, CancellationToken cancellationToken);
}
