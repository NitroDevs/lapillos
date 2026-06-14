using ConceptExplorer.AI;
using ConceptExplorer.Domain;
using ConceptExplorer.Storage;

namespace ConceptExplorer.Services;

public class ConceptService(
    IConceptRepository concepts,
    IJourneyRepository journeys,
    IConceptContentGeneratorFactory generatorFactory)
{
    public Task<IReadOnlyList<Concept>> GetByJourneyAsync(Guid journeyId, CancellationToken ct = default)
        => concepts.GetByJourneyAsync(journeyId, ct);

    public Task<Concept?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => concepts.GetByIdAsync(id, ct);

    public Task<string?> GetContentAsync(Guid conceptId, CancellationToken ct = default)
        => concepts.GetContentAsync(conceptId, ct);

    public Task<IReadOnlyList<Asset>> GetAssetsAsync(Guid conceptId, CancellationToken ct = default)
        => concepts.GetAssetsAsync(conceptId, ct);

    /// <summary>
    /// Generates and streams content for a concept. Yields text chunks as they arrive.
    /// Caller: await foreach + StateHasChanged() in ConceptPanel.
    /// </summary>
    public async IAsyncEnumerable<string> ExploreConceptAsync(
        Guid conceptId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var concept = await concepts.GetByIdAsync(conceptId, ct);
        if (concept is null) yield break;

        // If already explored, just signal done — caller reads cached content separately.
        if (concept.ExplorationStatus == ExplorationStatus.Reading)
        {
            yield break;
        }

        concept.ExplorationStatus = ExplorationStatus.Loading;
        await concepts.SaveAsync(concept, ct);
        yield return string.Empty; // signal Loading state to UI

        Concept? parentConcept = concept.ParentConceptId.HasValue
            ? await concepts.GetByIdAsync(concept.ParentConceptId.Value, ct)
            : null;

        var generator = await generatorFactory.GetCurrentAsync(ct);
        var generated = await generator.GenerateContentAsync(
            concept.Name, parentConcept?.Name, ct);

        // Yield content in word-sized chunks to simulate streaming
        var words = generated.Content.Split(' ');
        var buffer = string.Empty;
        foreach (var word in words)
        {
            buffer += (buffer.Length > 0 ? " " : "") + word;
            if (buffer.Length >= 40)
            {
                yield return buffer;
                buffer = string.Empty;
                await Task.Delay(10, ct); // pacing
            }
        }
        if (buffer.Length > 0) yield return buffer;

        // Save content and metadata
        await concepts.SaveContentAsync(conceptId, generated.Content, ct);

        concept.ExplorationStatus = ExplorationStatus.Reading;
        concept.RetrievalDate = DateTimeOffset.UtcNow;
        concept.Sources = [.. generated.Sources];
        await concepts.SaveAsync(concept, ct);

        // Save assets
        var assets = generated.Assets.Select(a => new Asset
        {
            ConceptId = conceptId,
            Type = a.Type,
            Url = a.Url,
            Reason = a.Reason,
            RetrievalDate = DateTimeOffset.UtcNow
        }).ToList();
        await concepts.SaveAssetsAsync(conceptId, assets, ct);

        // Create child concepts (unexplored related topics)
        foreach (var topic in generated.RelatedTopics)
        {
            var child = new Concept
            {
                JourneyId = concept.JourneyId,
                Name = topic,
                ParentConceptId = conceptId,
                ExplorationStatus = ExplorationStatus.Unexplored
            };
            await concepts.SaveAsync(child, ct);
        }

        // Update journey's last expanded date
        var journey = await journeys.GetByIdAsync(concept.JourneyId, ct);
        if (journey is not null)
        {
            journey.LastExpandedDate = DateTimeOffset.UtcNow;
            await journeys.SaveAsync(journey, ct);
        }
    }

    public async Task<IReadOnlyList<Concept>> RequestMoreRelatedTopicsAsync(
        Guid conceptId,
        int additionalCount,
        CancellationToken ct = default)
    {
        var concept = await concepts.GetByIdAsync(conceptId, ct);
        if (concept is null) return [];
        var content = await concepts.GetContentAsync(conceptId, ct);
        if (content is null) return [];

        var generator = await generatorFactory.GetCurrentAsync(ct);
        var topics = await generator.SuggestRelatedTopicsAsync(concept.Name, content, additionalCount, ct);

        var newConcepts = new List<Concept>();
        foreach (var topic in topics)
        {
            var child = new Concept
            {
                JourneyId = concept.JourneyId,
                Name = topic,
                ParentConceptId = conceptId,
                ExplorationStatus = ExplorationStatus.Unexplored
            };
            await concepts.SaveAsync(child, ct);
            newConcepts.Add(child);
        }
        return newConcepts;
    }

    public async Task<string> ExpandContentAsync(Guid conceptId, CancellationToken ct = default)
    {
        var concept = await concepts.GetByIdAsync(conceptId, ct);
        if (concept is null) return string.Empty;
        var existing = await concepts.GetContentAsync(conceptId, ct) ?? string.Empty;

        var generator = await generatorFactory.GetCurrentAsync(ct);
        var additional = await generator.ExpandContentAsync(concept.Name, existing, ct);

        var expanded = existing + "\n\n" + additional;
        await concepts.SaveContentAsync(conceptId, expanded, ct);

        concept.RetrievalDate = DateTimeOffset.UtcNow;
        await concepts.SaveAsync(concept, ct);

        return expanded;
    }

    public async Task RefreshContentAsync(Guid conceptId, CancellationToken ct = default)
    {
        var concept = await concepts.GetByIdAsync(conceptId, ct);
        if (concept is null) return;
        concept.ExplorationStatus = ExplorationStatus.Unexplored;
        await concepts.SaveAsync(concept, ct);
    }

    public async Task MarkAssetAccessedAsync(Guid conceptId, Guid assetId, CancellationToken ct = default)
    {
        var assets = (await concepts.GetAssetsAsync(conceptId, ct)).ToList();
        var asset = assets.FirstOrDefault(a => a.Id == assetId);
        if (asset is null) return;
        asset.Accessed = true;
        await concepts.SaveAssetsAsync(conceptId, assets, ct);
    }
}
