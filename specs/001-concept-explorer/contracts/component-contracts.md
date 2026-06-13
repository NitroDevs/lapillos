# Component Contracts: Concept Explorer

**Feature**: 001-concept-explorer
**Date**: 2026-06-13

Blazor component parameter contracts for the key UI components. All identifiers use
the ubiquitous language from the spec (Constitution III).

---

## Pages

### Home.razor (`/`)

Journey list page. No parameters.

**Responsibilities**:
- Displays all KnowledgeJourneys (active first, then archived) via `JourneyService.GetAllJourneysAsync()`
- "New Journey" action: text input → `JourneyService.CreateJourneyAsync()` → navigate to `/journey/{id}`
- Archive / Resume / Delete actions per journey row

---

### Journey.razor (`/journey/{JourneyId}`)

Main exploration page. Split layout: concept tree panel (left) + concept panel (right).

| Parameter | Type | Notes |
|-----------|------|-------|
| `JourneyId` | `Guid` | Route parameter |

**Responsibilities**:
- Loads the journey and all its concepts on mount
- Renders `<ConceptTree>` and `<ConceptPanel>` side-by-side
- Holds `SelectedConceptId` state; passed to both child components
- Listens for AG-UI streaming events to update concept content progressively

---

### Settings.razor (`/settings`)

AI provider configuration page. No parameters.

**Responsibilities**:
- Displays current provider and a masked API key input
- Saves via `ISettingsRepository`
- Shows validation error if content generation fails

---

## Shared Components

### ConceptTree.razor

Renders the KnowledgeJourney's concepts as a MudBlazor `MudTreeView<Concept>`.

| Parameter | Type | Notes |
|-----------|------|-------|
| `JourneyId` | `Guid` | Used to load concepts |
| `SelectedConceptId` | `Guid?` | Currently selected/highlighted node |
| `SelectedConceptIdChanged` | `EventCallback<Guid>` | Fires when user clicks a node |
| `Concepts` | `IReadOnlyList<Concept>` | Full concept list for the journey; parent owns this collection |

**Behaviour**:
- Tree is built from `Concepts` using `ParentConceptId` to construct parent-child relationships
- Each node shows: concept name + status icon
  - Unexplored: outlined circle icon, muted colour
  - Loading: spinner icon, accent colour
  - Reading: filled circle icon, primary colour
- Clicking a node fires `SelectedConceptIdChanged`
- Nodes expand/collapse using MudBlazor's built-in TreeView behaviour

---

### ConceptPanel.razor

Displays the content, sources, related topics, and assets for the selected concept.

| Parameter | Type | Notes |
|-----------|------|-------|
| `ConceptId` | `Guid?` | Null = no concept selected (shows prompt to select or start) |
| `OnRelatedTopicSelected` | `EventCallback<string>` | Fires when user clicks a related topic to explore |
| `OnRequestMoreRelatedTopics` | `EventCallback` | User wants more suggestions |
| `OnExpandConcept` | `EventCallback` | User wants more detail on this concept |
| `OnRefreshConcept` | `EventCallback` | User requests content refresh |

**Behaviour**:
- Loads concept metadata and content via `IConceptRepository`
- Displays content as Markdown-rendered HTML
- During `Loading` status: shows streaming text as AG-UI `TextMessageChunk` events arrive
- Shows retrieval date prominently (SC-004)
- Shows `<RelatedTopicList>` and `<AssetList>` below content

---

### RelatedTopicList.razor

Displays the related topic suggestions for a concept as clickable chips/cards.

| Parameter | Type | Notes |
|-----------|------|-------|
| `RelatedTopics` | `IReadOnlyList<string>` | Topic names to display |
| `OnTopicSelected` | `EventCallback<string>` | Fires when user selects a topic to explore |
| `OnRequestMore` | `EventCallback` | Fires when user requests additional suggestions |
| `IsLoading` | `bool` | Shows loading indicator while suggestions are being generated |

**Behaviour**:
- Unexplored topics show as clickable chips
- "Show more" button triggers `OnRequestMore`
- Already-explored topics (matching concept names in the journey's tree) show a distinct visited style

---

### AssetList.razor

Displays assets associated with a concept.

| Parameter | Type | Notes |
|-----------|------|-------|
| `Assets` | `IReadOnlyList<Asset>` | Assets to display |
| `OnAssetOpened` | `EventCallback<Guid>` | Fires with asset Id when user opens an asset |

**Behaviour**:
- Each asset shows: type icon, reason text, retrieval date
- Clicking an asset opens the URL in a new tab and fires `OnAssetOpened`
- Accessed assets show a "visited" style (distinct from unvisited)
