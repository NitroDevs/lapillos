using ConceptExplorer.Domain;

namespace ConceptExplorer.AI.Models;

public record GeneratedConceptContent(
    string Content,
    IReadOnlyList<string> RelatedTopics,
    IReadOnlyList<AssetSuggestion> Assets,
    IReadOnlyList<Source> Sources
);
