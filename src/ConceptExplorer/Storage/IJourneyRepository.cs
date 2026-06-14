using ConceptExplorer.Domain;

namespace ConceptExplorer.Storage;

public interface IJourneyRepository
{
    Task<IReadOnlyList<KnowledgeJourney>> GetAllAsync(CancellationToken ct = default);
    Task<KnowledgeJourney?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(KnowledgeJourney journey, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
