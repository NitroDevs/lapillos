# Service Interfaces: Concept Explorer

**Feature**: 001-concept-explorer
**Date**: 2026-06-13

These interfaces define the contracts between application layers. All identifiers use the
ubiquitous language from the spec (Constitution III).

---

## IConceptContentGenerator

Abstracts AI provider content generation. One implementation per provider
(AnthropicContentGenerator, OpenAiContentGenerator, GeminiContentGenerator).
The active implementation is resolved from DI based on `settings.json`.

Internally uses `Microsoft.Extensions.AI` (`IChatClient`) + AG-UI protocol for streaming.

```csharp
public interface IConceptContentGenerator
{
    /// Generate full content for a concept. Streams via AG-UI events.
    /// Returns once content is complete and ready to persist.
    Task<GeneratedConceptContent> GenerateContentAsync(
        string conceptName,
        string? parentConceptName,
        CancellationToken ct = default);

    /// Generate additional related topic suggestions from existing content.
    Task<IReadOnlyList<string>> SuggestRelatedTopicsAsync(
        string conceptName,
        string existingContent,
        int count,
        CancellationToken ct = default);

    /// Append deeper explanation to existing content.
    Task<string> ExpandContentAsync(
        string conceptName,
        string existingContent,
        CancellationToken ct = default);
}
```

**Streaming contract (AG-UI)**:
- `GenerateContentAsync` and `ExpandContentAsync` emit AG-UI events during generation.
- Callers (ConceptService) subscribe to AG-UI events to update the Blazor component state
  progressively (content appears as text chunks arrive).
- `SuggestRelatedTopicsAsync` is short enough to be non-streaming (single JSON response).

---

## IJourneyRepository

Persists and retrieves KnowledgeJourney records. The FileJourneyRepository implementation
reads/writes `data/journeys/{id}/journey.json`.

```csharp
public interface IJourneyRepository
{
    Task<IReadOnlyList<KnowledgeJourney>> GetAllAsync(CancellationToken ct = default);

    Task<KnowledgeJourney?> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task SaveAsync(KnowledgeJourney journey, CancellationToken ct = default);

    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
```

---

## IConceptRepository

Persists and retrieves Concept records and their associated content, assets, and sources.
The FileConceptRepository implementation maps to the per-concept folder structure described
in data-model.md.

```csharp
public interface IConceptRepository
{
    /// All concepts belonging to a journey (metadata only, no content text).
    Task<IReadOnlyList<Concept>> GetByJourneyAsync(Guid journeyId, CancellationToken ct = default);

    Task<Concept?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// Returns null if content.txt does not yet exist (Unexplored concept).
    Task<string?> GetContentAsync(Guid conceptId, CancellationToken ct = default);

    /// Saves concept.json (metadata + sources). Does not touch content or assets.
    Task SaveAsync(Concept concept, CancellationToken ct = default);

    /// Writes content.txt. Creates the file if absent; overwrites on refresh.
    Task SaveContentAsync(Guid conceptId, string content, CancellationToken ct = default);

    Task<IReadOnlyList<Asset>> GetAssetsAsync(Guid conceptId, CancellationToken ct = default);

    Task SaveAssetsAsync(Guid conceptId, IReadOnlyList<Asset> assets, CancellationToken ct = default);

    /// Deletes the entire concept folder including all sub-files.
    Task DeleteAsync(Guid conceptId, CancellationToken ct = default);

    /// Deletes all concept folders for a journey (used when deleting a journey).
    Task DeleteByJourneyAsync(Guid journeyId, CancellationToken ct = default);
}
```

---

## ISettingsRepository

Reads and writes `data/settings.json` (AI provider name + API key).

```csharp
public interface ISettingsRepository
{
    Task<AppSettings> GetAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);
}

public record AppSettings(ProviderType Provider, string ApiKey);
```

---

## IConceptContentGeneratorFactory

Resolves the active `IConceptContentGenerator` implementation at runtime based on the
persisted provider setting. Registered as a singleton; reads settings on first use.

```csharp
public interface IConceptContentGeneratorFactory
{
    Task<IConceptContentGenerator> GetCurrentAsync(CancellationToken ct = default);
}
```

---

## JourneyService

Orchestrates journey lifecycle. Calls `IJourneyRepository` and `IConceptRepository`.
Registered as a scoped service.

Key operations (not an interface — used directly by Blazor pages):

| Method | Description |
|--------|-------------|
| `CreateJourneyAsync(string startingConcept)` | Creates journey + root concept (Unexplored), returns journey |
| `ArchiveJourneyAsync(Guid journeyId)` | Sets status to Archived |
| `ResumeJourneyAsync(Guid journeyId)` | Sets status to Active |
| `DeleteJourneyAsync(Guid journeyId)` | Deletes journey folder and all concepts |
| `GetAllJourneysAsync()` | Returns all journeys ordered by LastExpandedDate desc |

---

## ConceptService

Orchestrates concept exploration lifecycle. Calls `IConceptRepository`,
`IConceptContentGeneratorFactory`, and emits AG-UI events for streaming.

Key operations:

| Method | Description |
|--------|-------------|
| `ExploreConceptAsync(Guid conceptId)` | Generates content; transitions Unexplored → Loading → Reading |
| `RequestMoreRelatedTopicsAsync(Guid conceptId, int additionalCount)` | Appends more related topic nodes |
| `ExpandConceptAsync(Guid conceptId)` | Appends more content to an existing Reading concept |
| `RefreshConceptAsync(Guid conceptId)` | Re-generates content; updates retrieval date |
| `MarkAssetAccessedAsync(Guid assetId)` | Sets asset.Accessed = true |
