using ConceptExplorer.Domain;

namespace ConceptExplorer.Storage;

public interface IConceptRepository
{
    Task<IReadOnlyList<Concept>> GetByJourneyAsync(Guid journeyId, CancellationToken ct = default);
    Task<Concept?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<string?> GetContentAsync(Guid conceptId, CancellationToken ct = default);
    Task SaveAsync(Concept concept, CancellationToken ct = default);
    Task SaveContentAsync(Guid conceptId, string content, CancellationToken ct = default);
    Task<IReadOnlyList<Asset>> GetAssetsAsync(Guid conceptId, CancellationToken ct = default);
    Task SaveAssetsAsync(Guid conceptId, IReadOnlyList<Asset> assets, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task DeleteByJourneyAsync(Guid journeyId, CancellationToken ct = default);
}
