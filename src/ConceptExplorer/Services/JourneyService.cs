using ConceptExplorer.Domain;
using ConceptExplorer.Storage;

namespace ConceptExplorer.Services;

public class JourneyService(IJourneyRepository journeys, IConceptRepository concepts)
{
    public async Task<KnowledgeJourney> CreateJourneyAsync(string startingConcept, CancellationToken ct = default)
    {
        var rootConcept = new Concept
        {
            JourneyId = Guid.Empty, // updated below
            Name = startingConcept,
            ExplorationStatus = ExplorationStatus.Unexplored
        };

        var journey = new KnowledgeJourney
        {
            Name = startingConcept,
            RootConceptId = rootConcept.Id
        };

        rootConcept.JourneyId = journey.Id;

        await journeys.SaveAsync(journey, ct);
        await concepts.SaveAsync(rootConcept, ct);

        return journey;
    }

    public Task<IReadOnlyList<KnowledgeJourney>> GetAllJourneysAsync(CancellationToken ct = default)
        => journeys.GetAllAsync(ct);

    public Task<KnowledgeJourney?> GetJourneyAsync(Guid id, CancellationToken ct = default)
        => journeys.GetByIdAsync(id, ct);

    public async Task ArchiveJourneyAsync(Guid id, CancellationToken ct = default)
    {
        var journey = await journeys.GetByIdAsync(id, ct);
        if (journey is null) return;
        journey.Status = JourneyStatus.Archived;
        await journeys.SaveAsync(journey, ct);
    }

    public async Task ResumeJourneyAsync(Guid id, CancellationToken ct = default)
    {
        var journey = await journeys.GetByIdAsync(id, ct);
        if (journey is null) return;
        journey.Status = JourneyStatus.Active;
        await journeys.SaveAsync(journey, ct);
    }

    public async Task DeleteJourneyAsync(Guid id, CancellationToken ct = default)
    {
        await concepts.DeleteByJourneyAsync(id, ct);
        await journeys.DeleteAsync(id, ct);
    }
}
