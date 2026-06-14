---
description: "Task list for Concept Explorer implementation"
---

# Tasks: Concept Explorer

**Input**: Design documents from `specs/001-concept-explorer/`

**Prerequisites**: plan.md ✅, spec.md ✅, data-model.md ✅, contracts/ ✅, research.md ✅

**Tests**: Not requested — prototype phase per constitution.

**Organization**: Tasks grouped by user story to enable independent implementation and testing.

## Format: `[ID] [P?] [Story?] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete sibling tasks)
- **[Story]**: Which user story this task belongs to (US1–US5)
- Include exact file paths in all task descriptions

## Path Conventions

All source paths are relative to the repository root:

```
src/ConceptExplorer/           ← single Blazor Server project
data/                          ← runtime data (gitignored)
specs/001-concept-explorer/    ← design docs
```

---

## Phase 1: Setup

**Purpose**: Initialize the .NET solution, project, and dependencies.

- [ ] T001 Create .NET 9 solution and Blazor Server project: `dotnet new sln -n ConceptExplorer` at repo root, `dotnet new blazorserver -n ConceptExplorer -o src/ConceptExplorer --no-https`; add project to solution
- [ ] T002 Add NuGet packages to `src/ConceptExplorer/ConceptExplorer.csproj`: MudBlazor, Microsoft.Extensions.AI, Microsoft.Extensions.AI.OpenAI, Anthropic.SDK, Google.AI.GenerativeAI; verify MAF .NET + AG-UI package name(s) from https://dojo.ag-ui.com/microsoft-agent-framework-dotnet and add them (CopilotKit is React-only — do NOT add it)
- [ ] T003 [P] Configure MudBlazor in `src/ConceptExplorer/Program.cs` (AddMudServices) and add MudBlazor imports to `src/ConceptExplorer/Components/_Imports.razor`
- [ ] T004 [P] Create `data/` directory at repo root with a template `data/settings.json` containing `{"Provider":"Claude","ApiKey":""}`; add `data/` to `.gitignore`
- [ ] T005 [P] Create subdirectory scaffolding under `src/ConceptExplorer/`: `Domain/`, `Storage/FileSystem/`, `AI/Models/`, `AI/Providers/`, `Services/`

**Checkpoint**: `dotnet build src/ConceptExplorer` succeeds with all packages resolved.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Domain entities, storage interfaces and implementations, AI interfaces, layout, and DI wiring. No user story can start until this phase is complete.

**⚠️ CRITICAL**: All user story phases depend on this phase completing first.

### Domain Entities

- [ ] T006 Create `src/ConceptExplorer/Domain/Enums.cs` with enums: `ExplorationStatus` (Unexplored, Loading, Reading), `JourneyStatus` (Active, Archived), `AssetType` (Image, Audio, Video, PDF), `SourceType` (Url, Model), `ProviderType` (Claude, OpenAI, Gemini)
- [ ] T007 [P] Create `src/ConceptExplorer/Domain/KnowledgeJourney.cs` with fields: `Id` (Guid), `Name` (string), `StartDate` (DateTimeOffset), `LastExpandedDate` (DateTimeOffset), `Status` (JourneyStatus), `RootConceptId` (Guid)
- [ ] T008 [P] Create `src/ConceptExplorer/Domain/Concept.cs` with fields: `Id` (Guid), `JourneyId` (Guid), `Name` (string), `ExplorationStatus` (ExplorationStatus), `RetrievalDate` (DateTimeOffset?), `ParentConceptId` (Guid?), `Sources` (List\<Source\>)
- [ ] T009 [P] Create `src/ConceptExplorer/Domain/Asset.cs` with fields: `Id` (Guid), `ConceptId` (Guid), `Type` (AssetType), `Url` (string), `RetrievalDate` (DateTimeOffset), `Accessed` (bool), `Reason` (string)
- [ ] T010 [P] Create `src/ConceptExplorer/Domain/Source.cs` with fields: `Type` (SourceType), `Value` (string)

### Storage Interfaces

- [ ] T011 Create `src/ConceptExplorer/Storage/IJourneyRepository.cs`: methods `GetAllAsync`, `GetByIdAsync`, `SaveAsync`, `DeleteAsync` — see contracts/service-interfaces.md
- [ ] T012 [P] Create `src/ConceptExplorer/Storage/IConceptRepository.cs`: methods `GetByJourneyAsync`, `GetByIdAsync`, `GetContentAsync`, `SaveAsync`, `SaveContentAsync`, `GetAssetsAsync`, `SaveAssetsAsync`, `DeleteAsync`, `DeleteByJourneyAsync` — see contracts/service-interfaces.md
- [ ] T013 [P] Create `src/ConceptExplorer/Storage/ISettingsRepository.cs` with `GetAsync` and `SaveAsync` methods; include `AppSettings` record with `Provider` (ProviderType) and `ApiKey` (string)

### File System Implementations

- [ ] T014 Implement `src/ConceptExplorer/Storage/FileSystem/FileJourneyRepository.cs`: reads/writes `data/journeys/{id}/journey.json` using System.Text.Json; implements `IJourneyRepository`; data root path injected via `IConfiguration`
- [ ] T015 [P] Implement `src/ConceptExplorer/Storage/FileSystem/FileConceptRepository.cs`: maps to `data/journeys/{journeyId}/concepts/{conceptId}/` folder structure (concept.json, content.txt, assets.json); implements `IConceptRepository`
- [ ] T016 [P] Implement `src/ConceptExplorer/Storage/FileSystem/FileSettingsRepository.cs`: reads/writes `data/settings.json`; implements `ISettingsRepository`; creates file with defaults if absent

### AI Interfaces and Models

- [ ] T017 Create `src/ConceptExplorer/AI/IConceptContentGenerator.cs` with methods: `GenerateContentAsync(string conceptName, string? parentConceptName, CancellationToken)`, `SuggestRelatedTopicsAsync(string conceptName, string content, int count, CancellationToken)`, `ExpandContentAsync(string conceptName, string existingContent, CancellationToken)`
- [ ] T018 [P] Create `src/ConceptExplorer/AI/Models/GeneratedConceptContent.cs` as a record with: `Content` (string), `RelatedTopics` (IReadOnlyList\<string\>), `Assets` (IReadOnlyList\<AssetSuggestion\>), `Sources` (IReadOnlyList\<Source\>)
- [ ] T019 [P] Create `src/ConceptExplorer/AI/Models/AssetSuggestion.cs` as a record with: `Type` (AssetType), `Url` (string), `Reason` (string)
- [ ] T020 [P] Create `src/ConceptExplorer/AI/IConceptContentGeneratorFactory.cs` with method `GetCurrentAsync(CancellationToken)` returning `Task<IConceptContentGenerator>`

### Layout and DI Wiring

- [ ] T021 Replace default Blazor layout with MudBlazor layout in `src/ConceptExplorer/Components/Layout/MainLayout.razor` (MudLayout, MudAppBar with title "Concept Explorer", MudDrawer for nav, MudMainContent); create `src/ConceptExplorer/Components/Layout/NavMenu.razor` with links to Home (`/`) and Settings (`/settings`)
- [ ] T022 Register all dependencies in `src/ConceptExplorer/Program.cs`: `IJourneyRepository` → `FileJourneyRepository`, `IConceptRepository` → `FileConceptRepository`, `ISettingsRepository` → `FileSettingsRepository`, `IConceptContentGeneratorFactory` → `ConceptContentGeneratorFactory`; bind `DataRoot` from `appsettings.json`; add `JourneyService` and `ConceptService` as scoped

**Checkpoint**: App starts on `http://localhost:5000` with MudBlazor layout and nav links visible. No runtime DI errors.

---

## Phase 3: User Story 1 — Start a Knowledge Journey (Priority: P1) 🎯 MVP

**Goal**: User enters a concept, content is generated via AI with AG-UI streaming, result shown with 4 related topics and the concept tree root node.

**Independent Test**: Launch app → configure provider in settings → return to home → enter "Quantum Entanglement" → start journey → verify content streams into the panel → retrieval date visible → 4 related topics listed → `data/journeys/{id}/concepts/{root-id}/content.txt` exists.

### AI Provider Implementations

- [ ] T023 Implement `src/ConceptExplorer/AI/Providers/AnthropicContentGenerator.cs`: uses `Anthropic.SDK` IChatClient; implements `IConceptContentGenerator`; `GenerateContentAsync` returns structured JSON (content markdown, 4 related topics, asset suggestions) via a system prompt instructing the model to respond in JSON
- [ ] T024 [P] Implement `src/ConceptExplorer/AI/Providers/OpenAiContentGenerator.cs`: uses `Microsoft.Extensions.AI.OpenAI` IChatClient; same interface contract as Anthropic implementation; same JSON-structured prompt
- [ ] T025 [P] Implement `src/ConceptExplorer/AI/Providers/GeminiContentGenerator.cs`: uses `Google.AI.GenerativeAI` IChatClient adapter; same interface contract
- [ ] T026 Implement `src/ConceptExplorer/AI/Providers/ConceptContentGeneratorFactory.cs`: reads `AppSettings` via `ISettingsRepository`; resolves and returns the matching `IConceptContentGenerator` implementation; caches the resolved instance until provider changes

### AG-UI Streaming Integration

- [ ] T027 Integrate MAF + AG-UI streaming into `src/ConceptExplorer/Services/ConceptService.cs`: configure an MAF agent run inside `ExploreConceptAsync`; expose the stream of `TextMessageChunk` events as `IAsyncEnumerable<string>` so `ConceptPanel` can `await foreach` each chunk and call `StateHasChanged()` — Blazor Server's SignalR carries the DOM diffs to the browser automatically; CopilotKit is NOT used (React-only)

### Core Services

- [ ] T028 [US1] Implement `src/ConceptExplorer/Services/JourneyService.cs` with `CreateJourneyAsync(string startingConcept)`: creates `KnowledgeJourney` record (Active, StartDate = now, LastExpandedDate = now), saves via `IJourneyRepository`, creates root `Concept` (Unexplored, ParentConceptId = null), saves via `IConceptRepository`, returns the new journey
- [ ] T029 [US1] Implement `ConceptService.ExploreConceptAsync(Guid conceptId)` in `src/ConceptExplorer/Services/ConceptService.cs`: transitions concept Unexplored → Loading → Reading; calls `IConceptContentGeneratorFactory.GetCurrentAsync` then `GenerateContentAsync`; saves content via `IConceptRepository.SaveContentAsync`; creates `IConceptRepository.SaveAsync` for 4 child Concept records (Unexplored); saves assets; updates `RetrievalDate`; updates journey `LastExpandedDate`

### Pages and Components

- [ ] T030 [US1] Create `src/ConceptExplorer/Components/Pages/Home.razor`: text input for concept name, "Start Journey" button calling `JourneyService.CreateJourneyAsync` then navigating to `/journey/{id}`; show a loading indicator while creating
- [ ] T031 [US1] Create `src/ConceptExplorer/Components/Pages/Journey.razor` (route `/journey/{JourneyId:guid}`): loads journey and all concepts on `OnInitializedAsync`; split layout (left: ConceptTree, right: ConceptPanel); holds `SelectedConceptId` state; auto-selects root concept and triggers exploration on load
- [ ] T032 [US1] Create `src/ConceptExplorer/Components/Shared/ConceptTree.razor`: renders concepts using `MudTreeView<Concept>` built from `ParentConceptId` hierarchy; each node shows name + status icon (Unexplored = outlined circle, Loading = MudProgressCircular, Reading = filled circle); fires `SelectedConceptIdChanged` on click; parameters: `Concepts`, `SelectedConceptId`, `SelectedConceptIdChanged` — see contracts/component-contracts.md
- [ ] T033 [US1] Create `src/ConceptExplorer/Components/Shared/AssetList.razor`: displays `IReadOnlyList<Asset>`; each row shows type icon, reason, retrieval date; clicking opens URL in new tab and fires `OnAssetOpened`; visited assets get a muted style — see contracts/component-contracts.md
- [ ] T034 [US1] Create `src/ConceptExplorer/Components/Shared/RelatedTopicList.razor`: displays `IReadOnlyList<string>` as MudChip items; fires `OnTopicSelected` on click; "Show more" MudButton fires `OnRequestMore`; `IsLoading` shows a spinner — see contracts/component-contracts.md
- [ ] T035 [US1] Create `src/ConceptExplorer/Components/Shared/ConceptPanel.razor`: displays selected concept's content (Markdown rendered as HTML), retrieval date, Sources list, RelatedTopicList, and AssetList; subscribes to AG-UI streaming channel to append text chunks during Loading status; parameters: `ConceptId`, `OnRelatedTopicSelected`, `OnRequestMoreRelatedTopics`, `OnExpandConcept`, `OnRefreshConcept` — see contracts/component-contracts.md
- [ ] T036 [US1] Wire `Journey.razor` callbacks: `ConceptPanel.OnRelatedTopicSelected` → create child concept + call `ConceptService.ExploreConceptAsync`; `ConceptTree.SelectedConceptIdChanged` → update panel; auto-call `ExploreConceptAsync` on root concept after journey loads

**Checkpoint**: User Story 1 fully functional and independently testable per quickstart.md Scenario 2.

---

## Phase 4: User Story 2 — Explore and Navigate the Concept Tree (Priority: P2)

**Goal**: Clicking a related topic generates content for it as a child node; the tree updates live; clicking any tree node switches the panel to that concept's cached content.

**Independent Test**: From a loaded journey, click a related topic chip → child node appears in tree → content streams → navigate back to root via tree click → cached content loads instantly (no re-generation).

- [ ] T037 [US2] Update `src/ConceptExplorer/Components/Shared/RelatedTopicList.razor` to fire `OnTopicSelected` with the topic name when a chip is clicked; visually distinguish chips whose name matches an already-existing concept node in the journey (pass `ExistingConceptNames` as a parameter)
- [ ] T038 [US2] Update `src/ConceptExplorer/Components/Pages/Journey.razor` to handle `OnRelatedTopicSelected`: look up or create a child `Concept` (Unexplored) in the repository for the selected topic name under the current concept; call `ConceptService.ExploreConceptAsync` on the new child; refresh the `Concepts` list passed to `ConceptTree`
- [ ] T039 [US2] Update `src/ConceptExplorer/Components/Shared/ConceptTree.razor` to rebuild the tree structure reactively as new concepts are added to the `Concepts` list; ensure all nodes remain clickable and expanded state is preserved across updates
- [ ] T040 [US2] Implement `ConceptService.RequestMoreRelatedTopicsAsync(Guid conceptId, int additionalCount)` in `src/ConceptExplorer/Services/ConceptService.cs`: loads existing content; calls `IConceptContentGenerator.SuggestRelatedTopicsAsync`; creates new Unexplored child Concept records; returns new concept list; wire to `ConceptPanel.OnRequestMoreRelatedTopics`

**Checkpoint**: User Story 2 independently testable per quickstart.md Scenario 3 and 4.

---

## Phase 5: User Story 3 — Manage Knowledge Journeys (Priority: P3)

**Goal**: Journey list shows all journeys with dates and status; Archive, Resume, and Delete work correctly.

**Independent Test**: Create two journeys → archive one → verify list → resume it → delete the other → verify `data/journeys/` folder is removed.

- [ ] T041 [US3] Add `ArchiveJourneyAsync`, `ResumeJourneyAsync`, `DeleteJourneyAsync`, and `GetAllJourneysAsync` to `src/ConceptExplorer/Services/JourneyService.cs`; `DeleteJourneyAsync` calls `IConceptRepository.DeleteByJourneyAsync` then `IJourneyRepository.DeleteAsync`
- [ ] T042 [US3] Update `src/ConceptExplorer/Components/Pages/Home.razor` to show a journey list (MudTable or MudList) with columns: name, start date, last-expanded date, status badge; action buttons per row: Archive/Resume (toggle by status), Delete (with confirmation dialog); "New Journey" form remains at top

**Checkpoint**: User Story 3 independently testable per quickstart.md Scenario 6.

---

## Phase 6: User Story 4 — Configure AI Provider (Priority: P4)

**Goal**: User selects a provider and enters an API key via the Settings page; all subsequent generation uses the configured provider.

**Independent Test**: Open Settings → select OpenAI → enter key → save → generate content for a new concept → source recorded as "model" → switch to Claude → generate again → both work independently.

- [ ] T043 [US4] Create `src/ConceptExplorer/Components/Pages/Settings.razor` (route `/settings`): MudSelect for ProviderType, MudTextField for API key (type password), Save button calling `ISettingsRepository.SaveAsync`; show success/error snackbar; load current settings on init
- [ ] T044 [US4] Update `src/ConceptExplorer/Components/Layout/NavMenu.razor` to add a Settings nav link pointing to `/settings`
- [ ] T045 [US4] Update `src/ConceptExplorer/AI/Providers/ConceptContentGeneratorFactory.cs` to invalidate its cached provider instance when `ISettingsRepository.SaveAsync` is called (use an event, `IOptionsMonitor`, or simply re-read on each call with a short-lived cache)

**Checkpoint**: User Story 4 independently testable per quickstart.md Scenarios 1 and 2 (with provider switch).

---

## Phase 7: User Story 5 — Refresh Cached Content (Priority: P5)

**Goal**: User can request a refresh of any concept's content; retrieval date updates; file on disk is overwritten.

**Independent Test**: Read concept → note retrieval date → click Refresh → content re-generates → retrieval date is newer → `content.txt` on disk is overwritten.

- [ ] T046 [US5] Implement `ConceptService.RefreshConceptAsync(Guid conceptId)` in `src/ConceptExplorer/Services/ConceptService.cs`: re-calls `GenerateContentAsync`; overwrites `content.txt`; updates `RetrievalDate` and `Sources`; replaces assets; transitions through Loading → Reading
- [ ] T047 [US5] Implement `ConceptService.ExpandContentAsync(Guid conceptId)` in `src/ConceptExplorer/Services/ConceptService.cs`: calls `IConceptContentGenerator.ExpandContentAsync` with existing content; appends result to `content.txt`; updates `RetrievalDate`
- [ ] T048 [US5] Add Refresh and "Tell me more" buttons to `src/ConceptExplorer/Components/Shared/ConceptPanel.razor`; wire to `OnRefreshConcept` and `OnExpandConcept` callbacks on `Journey.razor` which call `ConceptService.RefreshConceptAsync` and `ConceptService.ExpandContentAsync`

**Checkpoint**: User Story 5 independently testable per quickstart.md Scenarios 5 and 7.

---

## Phase 8: Polish & Cross-Cutting Concerns

**Purpose**: Error handling, edge cases, asset access tracking, and end-to-end validation.

- [ ] T049 [P] Add MudSnackbar error display to `src/ConceptExplorer/Components/Pages/Journey.razor` for AI generation failures (FR-025): catch exceptions from `ConceptService` calls; reset concept to Unexplored status on failure; show actionable error message
- [ ] T050 [P] Handle empty related topics edge case in `src/ConceptExplorer/Components/Shared/RelatedTopicList.razor`: when `RelatedTopics` is empty and `IsLoading` is false, show a "No suggestions available — try requesting more" message with the "Show more" button visible
- [ ] T051 [P] Implement `ConceptService.MarkAssetAccessedAsync(Guid assetId)` in `src/ConceptExplorer/Services/ConceptService.cs`; wire to `AssetList.OnAssetOpened` callback via `ConceptPanel` and `Journey.razor`
- [ ] T052 [P] Add `data/` directory entry to `.gitignore` (verify it exists); add a `data/settings.json` with empty defaults to the repository as `data/settings.example.json` for reference
- [ ] T053 Run all quickstart.md validation scenarios (Scenarios 1–8) end-to-end and fix any regressions found

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No dependencies — start immediately
- **Foundational (Phase 2)**: Depends on Setup — BLOCKS all user story phases
- **US1 (Phase 3)**: Depends on Foundational — first story, no story dependencies
- **US2 (Phase 4)**: Depends on US1 — requires working exploration and tree
- **US3 (Phase 5)**: Depends on Foundational — independent of US1/US2 (journey list only needs repository layer)
- **US4 (Phase 6)**: Depends on Foundational — Settings page and factory update are independent; must be done before end-to-end US1 test
- **US5 (Phase 7)**: Depends on US1 — requires working `ExploreConceptAsync` and `ConceptPanel`
- **Polish (Phase 8)**: Depends on all desired stories being complete

### User Story Dependencies

- **US1 (P1)**: After Foundational
- **US2 (P2)**: After US1 (needs working tree and content panel)
- **US3 (P3)**: After Foundational (can run in parallel with US1/US2 if desired)
- **US4 (P4)**: After Foundational (can run in parallel; Settings page is independent)
- **US5 (P5)**: After US1

### Within Each Phase

- Domain entity tasks (T007–T010): all parallel
- Repository interface tasks (T011–T013): all parallel
- Repository implementation tasks (T014–T016): all parallel (after interfaces)
- AI provider tasks (T023–T025): all parallel (after T017–T020)
- Component tasks within a story: AssetList and RelatedTopicList parallel; ConceptPanel after both

---

## Parallel Example: Phase 2 Foundational

```text
# Run all domain entities in parallel:
T007 KnowledgeJourney.cs
T008 Concept.cs
T009 Asset.cs
T010 Source.cs

# Once entities done, run all interfaces in parallel:
T011 IJourneyRepository.cs
T012 IConceptRepository.cs
T013 ISettingsRepository.cs

# Once interfaces done, run all implementations in parallel:
T014 FileJourneyRepository.cs
T015 FileConceptRepository.cs
T016 FileSettingsRepository.cs
```

## Parallel Example: User Story 1

```text
# AI providers (parallel, after T017-T020):
T023 AnthropicContentGenerator.cs
T024 OpenAiContentGenerator.cs
T025 GeminiContentGenerator.cs

# Simple components (parallel):
T033 AssetList.razor
T034 RelatedTopicList.razor
```

---

## Implementation Strategy

### MVP First (User Story 1 Only)

1. Complete Phase 1: Setup
2. Complete Phase 2: Foundational (CRITICAL — blocks everything)
3. Complete Phase 3: User Story 1
4. **STOP AND VALIDATE**: Run quickstart.md Scenario 2 end-to-end
5. Demo: Start a journey, watch content stream in, see related topics

### Incremental Delivery

1. Setup + Foundational → App runs, layout visible
2. US4 (Settings) → Can configure provider ← do this before US1 end-to-end test
3. US1 → Content generation works, journey starts
4. US2 → Tree branching works, navigation works
5. US3 → Journey management works
6. US5 → Refresh/expand works
7. Polish → Error handling, edge cases

---

## Notes

- `[P]` tasks = different files, no dependency on incomplete sibling tasks in the same phase
- `[Story]` label maps task to its user story for traceability
- Each story's checkpoint is independently verifiable via quickstart.md
- Commit after each phase checkpoint (Constitution II — Commit Discipline)
- All C# identifiers MUST match the ubiquitous language: `KnowledgeJourney`, `Concept`, `Connection`, `Asset`, `Source`, `ExplorationStatus`, `RelatedTopic` (Constitution III)
- Dependency build-vs-buy decisions are documented in research.md (Constitution IV)
- Complexity Tracking violations are documented in plan.md (Constitution V)
