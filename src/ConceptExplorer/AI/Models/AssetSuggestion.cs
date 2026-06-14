using ConceptExplorer.Domain;

namespace ConceptExplorer.AI.Models;

public record AssetSuggestion(AssetType Type, string Url, string Reason);
