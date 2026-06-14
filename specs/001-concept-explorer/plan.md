# Implementation Plan: Concept Explorer

**Branch**: `001-concept-explorer` | **Date**: 2026-06-13 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/001-concept-explorer/spec.md`

## Summary

A local single-user Blazor Server web application for AI-driven concept exploration through
navigable knowledge journeys. Users enter a starting concept, receive streaming AI-generated
content and related topic suggestions, and build a visual concept tree they can navigate,
revisit, and expand. Content is stored as files on the local machine. Three AI providers
are supported (Claude, OpenAI, Gemini) via user-configured API keys.

**Key technology decisions** (see [research.md](research.md) for rationale):
- **Microsoft.Extensions.AI (MEAI)** — unified `IChatClient` abstraction across all three providers
- **AG-UI protocol** — streaming event protocol for AI agent → Blazor UI communication
- **MudBlazor** — UI component library providing TreeView, forms, and layout
- **File/folder storage** — JSON + plain-text files with repository abstraction for future swap

## Technical Context

**Language/Version**: C# 14 / .NET 10

**Primary Dependencies**:
- ASP.NET Core + Blazor Server (built-in to .NET 10)
- MudBlazor (TreeView, forms, dialogs, layout)
- Microsoft.Extensions.AI (IChatClient abstraction)
- AG-UI .NET SDK + Microsoft Agent Framework .NET (streaming events)
- Anthropic.SDK (Claude provider, IChatClient adapter)
- OpenAI + Microsoft.Extensions.AI.OpenAI (OpenAI provider)
- Google.AI.GenerativeAI (Gemini provider, IChatClient adapter)

**Storage**: File/folder JSON + txt, with `IJourneyRepository` / `IConceptRepository` / `ISettingsRepository` abstraction layer

**Testing**: xUnit — prototype phase; tests not mandatory for initial implementation

**Target Platform**: localhost, Windows desktop, modern browser

**Project Type**: Single-project Blazor Server web app

**Performance Goals**: First content visible within 60s (SC-001); stored content instant on revisit (SC-003)

**Constraints**: Single user, no auth, localhost only, no cloud sync

**Scale/Scope**: Single user; dozens of journeys, hundreds of concepts

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Pre-Design | Post-Design | Notes |
|-----------|-----------|------------|-------|
| I. Prototype Velocity | ✅ | ✅ | No backwards compat; free to iterate |
| II. Commit Discipline | ✅ | ✅ | Incremental story-based phases support frequent commits |
| III. Ubiquitous Language | ✅ | ✅ | All spec terms map directly to C# identifiers (see data-model.md) |
| IV. Minimal Dependencies | ⚠️ Justified | ⚠️ Justified | See Complexity Tracking — all dependencies are non-duplicative |
| V. Simplicity First | ✅ | ✅ | Single project, file storage, no auth, no background services |

## Project Structure

### Documentation (this feature)

```text
specs/001-concept-explorer/
├── plan.md              # This file
├── research.md          # Phase 0 output
├── data-model.md        # Phase 1 output
├── quickstart.md        # Phase 1 output
├── contracts/
│   ├── service-interfaces.md   # Phase 1 output
│   └── component-contracts.md  # Phase 1 output
└── tasks.md             # Phase 2 output (/speckit-tasks — not yet created)
```

### Source Code (repository root)

```text
src/
└── ConceptExplorer/
    ├── ConceptExplorer.csproj
    ├── Program.cs
    ├── appsettings.json
    ├── Components/
    │   ├── App.razor
    │   ├── Routes.razor
    │   ├── Layout/
    │   │   ├── MainLayout.razor
    │   │   └── NavMenu.razor
    │   ├── Pages/
    │   │   ├── Home.razor           # Journey list (US3)
    │   │   ├── Journey.razor        # Concept tree + concept panel (US1, US2)
    │   │   └── Settings.razor       # AI provider configuration (US4)
    │   └── Shared/
    │       ├── ConceptTree.razor    # MudBlazor TreeView of concepts
    │       ├── ConceptPanel.razor   # Content, sources, related topics, assets
    │       ├── RelatedTopicList.razor
    │       └── AssetList.razor
    ├── Domain/
    │   ├── KnowledgeJourney.cs
    │   ├── Concept.cs
    │   ├── Asset.cs
    │   ├── Source.cs
    │   └── Enums.cs                 # ExplorationStatus, JourneyStatus, AssetType, SourceType, ProviderType
    ├── Storage/
    │   ├── IJourneyRepository.cs
    │   ├── IConceptRepository.cs
    │   ├── ISettingsRepository.cs
    │   └── FileSystem/
    │       ├── FileJourneyRepository.cs
    │       ├── FileConceptRepository.cs
    │       └── FileSettingsRepository.cs
    ├── AI/
    │   ├── IConceptContentGenerator.cs
    │   ├── IConceptContentGeneratorFactory.cs
    │   ├── Models/
    │   │   ├── GeneratedConceptContent.cs
    │   │   └── AssetSuggestion.cs
    │   └── Providers/
    │       ├── AnthropicContentGenerator.cs
    │       ├── OpenAiContentGenerator.cs
    │       └── GeminiContentGenerator.cs
    └── Services/
        ├── JourneyService.cs
        └── ConceptService.cs

data/                                # Runtime data — add to .gitignore
  settings.json
  journeys/
    {journey-id}/
      journey.json
      concepts/
        {concept-id}/
          concept.json
          content.txt
          assets.json
```

**Structure Decision**: Single Blazor Server project. Domain, Storage, AI, and Services layers
in separate namespaces within the same project. `Storage/FileSystem/` subfolder allows adding
`Storage/Sqlite/` later without changing application logic. `data/` directory is gitignored.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| MudBlazor UI library | Provides TreeView, forms, dialogs, snackbar, and layout in one package | Raw HTML/CSS interactive tree with expand/collapse and status icons is substantial effort for a prototype; .NET has no built-in TreeView component |
| Data access abstraction (3 repository interfaces) | Explicitly required by spec (swappable storage) | Direct file I/O in service classes would require touching multiple files to migrate to SQLite; each interface is ~5 methods — minimal overhead |
| AG-UI protocol + Microsoft Agent Framework | Enables real-time content streaming to Blazor UI during AI generation | Without streaming, users wait 10-30s with no visible progress; custom SSE wiring would be equivalent complexity without the standard protocol |
| 3 AI provider SDKs | One per supported provider (Claude, OpenAI, Gemini) | No single SDK supports all three without custom HTTP — non-duplicative |
