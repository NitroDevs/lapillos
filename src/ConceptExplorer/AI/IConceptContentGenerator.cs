using ConceptExplorer.AI.Models;

namespace ConceptExplorer.AI;

public interface IConceptContentGenerator
{
    Task<GeneratedConceptContent> GenerateContentAsync(
        string conceptName,
        string? parentConceptName,
        CancellationToken ct = default);

    Task<IReadOnlyList<string>> SuggestRelatedTopicsAsync(
        string conceptName,
        string content,
        int count,
        CancellationToken ct = default);

    Task<string> ExpandContentAsync(
        string conceptName,
        string existingContent,
        CancellationToken ct = default);
}
