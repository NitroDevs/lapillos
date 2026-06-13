# Data Model: Concept Explorer

**Feature**: 001-concept-explorer
**Date**: 2026-06-13

All terms match the ubiquitous language established in the spec (Constitution III).

---

## Entities

### KnowledgeJourney

Represents an independent exploration session. One journey contains one concept tree.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | `Guid` | Unique identifier |
| `Name` | `string` | Derived from the starting concept name |
| `StartDate` | `DateTimeOffset` | Set when journey is created |
| `LastExpandedDate` | `DateTimeOffset` | Updated each time a new concept is added |
| `Status` | `JourneyStatus` | `Active` or `Archived` |
| `RootConceptId` | `Guid` | Reference to the starting concept node |

**Validation rules**:
- `Name` MUST NOT be empty
- `LastExpandedDate` >= `StartDate`
- `RootConceptId` MUST reference an existing concept with `ParentConceptId == null`

---

### Concept

A topic node within a knowledge journey. Always belongs to exactly one journey.
Each concept is an independent node — the same name appearing in two branches is two
separate concept records (no deduplication).

| Field | Type | Notes |
|-------|------|-------|
| `Id` | `Guid` | Unique identifier |
| `JourneyId` | `Guid` | Parent journey |
| `Name` | `string` | The topic name |
| `ExplorationStatus` | `ExplorationStatus` | `Unexplored`, `Loading`, or `Reading` |
| `RetrievalDate` | `DateTimeOffset?` | Null when `Unexplored`; set when content is first generated |
| `ParentConceptId` | `Guid?` | Null for the root concept; otherwise points to parent concept |
| `Sources` | `List<Source>` | Origins of the concept's content |

**Content**: stored as a separate `content.txt` file on disk (not a field on Concept).
This keeps concept metadata lightweight and allows content to be replaced independently.

**State transitions**:

```
Unexplored ──(user selects)──► Loading ──(content ready)──► Reading
                                  │
                            (generation fails)
                                  ▼
                             Unexplored  (reset, error displayed)
```

**Validation rules**:
- `Name` MUST NOT be empty
- `RetrievalDate` MUST be non-null when `ExplorationStatus == Reading`
- `ParentConceptId` MUST reference a concept in the same journey (or be null)

---

### Asset

A media item (image, audio, video, or PDF) associated with a concept.
Represented as a public URL; the app displays it inline and does not download or store the file.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | `Guid` | Unique identifier |
| `ConceptId` | `Guid` | Owning concept |
| `Type` | `AssetType` | `Image`, `Audio`, `Video`, or `PDF` |
| `Url` | `string` | Public URL to the asset |
| `RetrievalDate` | `DateTimeOffset` | When the AI identified and included this asset |
| `Accessed` | `bool` | True once the user has opened/viewed the asset |
| `Reason` | `string` | Short description of why the AI included this asset |

**Validation rules**:
- `Url` MUST be a valid absolute URL
- `Reason` MUST NOT be empty

---

### Source

Records the origin of a concept's content or an individual asset.

| Field | Type | Notes |
|-------|------|-------|
| `Type` | `SourceType` | `Url` or `Model` |
| `Value` | `string` | The URL string, or the literal `"model"` |

---

## Enumerations

```csharp
enum ExplorationStatus { Unexplored, Loading, Reading }
enum JourneyStatus     { Active, Archived }
enum AssetType         { Image, Audio, Video, PDF }
enum SourceType        { Url, Model }
enum ProviderType      { Claude, OpenAI, Gemini }
```

---

## AI Models (not persisted — used for generation workflow)

### GeneratedConceptContent

Result returned by `IConceptContentGenerator.GenerateContentAsync`.

| Field | Type | Notes |
|-------|------|-------|
| `Content` | `string` | Full generated text (Markdown) |
| `RelatedTopics` | `IReadOnlyList<string>` | 4 suggested related topic names |
| `Assets` | `IReadOnlyList<AssetSuggestion>` | Suggested assets |
| `Sources` | `IReadOnlyList<Source>` | Sources cited in the content |

### AssetSuggestion

Intermediate model during generation, before the Asset is persisted.

| Field | Type | Notes |
|-------|------|-------|
| `Type` | `AssetType` | |
| `Url` | `string` | |
| `Reason` | `string` | |

---

## App Settings (persisted in `data/settings.json`)

```json
{
  "Provider": "Claude",
  "ApiKey": ""
}
```

`data/settings.json` MUST be added to `.gitignore` to prevent API key exposure.

---

## File Storage Layout

```
data/
  settings.json
  journeys/
    {journey-id}/
      journey.json            ← KnowledgeJourney fields (Id, Name, Status, dates, RootConceptId)
      concepts/
        {concept-id}/
          concept.json        ← Concept fields (Id, Name, Status, dates, ParentConceptId, Sources)
          content.txt         ← Generated content text (absent if Unexplored)
          assets.json         ← List<Asset> for this concept
```

### journey.json example

```json
{
  "Id": "a1b2c3d4-...",
  "Name": "Quantum Entanglement",
  "StartDate": "2026-06-13T10:00:00Z",
  "LastExpandedDate": "2026-06-13T11:30:00Z",
  "Status": "Active",
  "RootConceptId": "e5f6a7b8-..."
}
```

### concept.json example

```json
{
  "Id": "e5f6a7b8-...",
  "JourneyId": "a1b2c3d4-...",
  "Name": "Quantum Entanglement",
  "ExplorationStatus": "Reading",
  "RetrievalDate": "2026-06-13T10:05:00Z",
  "ParentConceptId": null,
  "Sources": [
    { "Type": "Model", "Value": "model" }
  ]
}
```

### assets.json example

```json
[
  {
    "Id": "c9d0e1f2-...",
    "ConceptId": "e5f6a7b8-...",
    "Type": "Image",
    "Url": "https://upload.wikimedia.org/wikipedia/commons/...",
    "RetrievalDate": "2026-06-13T10:05:00Z",
    "Accessed": false,
    "Reason": "Diagram illustrating entangled particle pairs"
  }
]
```
