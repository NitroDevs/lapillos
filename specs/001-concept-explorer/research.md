# Research: Concept Explorer

**Feature**: 001-concept-explorer
**Date**: 2026-06-13

## 1. AI Provider Integration

### Decision
Use **Microsoft.Extensions.AI (MEAI)** as the unified AI abstraction layer. MEAI provides an
`IChatClient` interface that all three required providers implement via official adapters, removing
the need for custom per-provider wiring.

### Rationale
- Single interface (`IChatClient`) across Claude, OpenAI, and Gemini — swap providers by changing
  DI registration, zero application code changes.
- Official Microsoft project (.NET 9+), aligns with the ASP.NET Core + Blazor Server stack on .NET 10.
- Lighter than Semantic Kernel: no orchestration overhead, no prompt pipeline abstraction needed
  for this use case (we write prompts directly).
- All three providers have MEAI-compatible packages.

### NuGet Packages

| Provider | Package | Notes |
|----------|---------|-------|
| Abstraction | `Microsoft.Extensions.AI` | Core `IChatClient` interface |
| OpenAI | `Microsoft.Extensions.AI.OpenAI` | Official Microsoft/OpenAI adapter |
| Anthropic (Claude) | `Anthropic.SDK` | Community-maintained; most mature .NET Claude client; exposes `IChatClient` via `.AsIChatClient()` |
| Google (Gemini) | `Google_GenerativeAI.Microsoft` | Wraps Google's official GenerativeAI SDK; provides `IChatClient` for MEAI |

### Alternatives Considered
- **Semantic Kernel**: More capable orchestration framework but adds significant abstraction
  overhead (skills, planners, memory). YAGNI for a prototype that only needs chat completions.
- **Individual provider SDKs without MEAI**: Would require a custom `IConceptContentGenerator`
  adapter per provider. MEAI makes the abstraction redundant.

### Build-vs-Buy Note (Constitution IV)
All four packages are non-duplicative: one shared interface + one package per provider.
No alternative avoids provider-specific packages without writing custom HTTP clients from scratch.

---

## 2. Tree Visualization

### Decision
Use **MudBlazor TreeView** (`MudTreeView<T>`) for the concept tree panel.

### Rationale
- User explicitly selected MudBlazor TreeView: https://www.mudblazor.com/components/treeview
- MudBlazor is a single dependency that covers TreeView, forms, dialogs, snackbars, and layout —
  eliminating the need for additional component libraries.
- MudBlazor supports CSS-based animations and transitions (expand/collapse, node state changes).
- The TreeView renders a hierarchical list tree: concept nodes are collapsible, clickable, and
  display custom content (name + status icon). This is the right UI pattern for prototype —
  a 2D canvas graph would require a JS library and significantly more effort.
- Blazor Server compatible: no JS interop required for tree interaction.

### Visual Design
The concept tree will render as a left-panel sidebar tree list:
- Each node shows: concept name + status icon (unexplored / loading / reading).
- Clicking a node loads that concept's content in the main panel.
- Nodes expand automatically when their children are added.
- MudBlazor's built-in CSS transitions handle expand/collapse animation.

### Alternatives Considered
- **Raw SVG tree**: Full control over 2D positioning, but requires significant custom layout logic
  (tree layout algorithm, pan/zoom handling). Too much effort for a prototype.
- **D3.js / vis.js via JS interop**: Powerful graph layouts, but adds a JS dependency and
  SignalR/Blazor interop complexity. Violates Constitution V for a prototype.
- **CSS-only nested list**: No tree library needed, but no built-in expand/collapse or
  status icons without custom CSS.

### Build-vs-Buy Note (Constitution IV)
MudBlazor is justified as a single UI component library dependency replacing custom component
work across TreeView, forms, dialogs, and status badges. Recorded in plan's Complexity Tracking.

---

## 3. File-Based Storage Structure

### Decision
One folder per Knowledge Journey, one subfolder per Concept. All metadata as JSON; content as
a separate plain-text file.

```
data/
  settings.json                   # AI provider config (API key, provider name)
  journeys/
    {journey-id}/
      journey.json                # KnowledgeJourney metadata
      concepts/
        {concept-id}/
          concept.json            # Concept metadata, sources, parent link
          content.txt             # Generated content (absent if Unexplored)
          assets.json             # List of Asset records
```

### Rationale
- Human-readable: developers can inspect and edit data directly during prototyping.
- Content in a separate file: easy to read and replace without touching metadata JSON.
- No migration needed if individual files are updated (partial writes are safe).
- Aligns with Constitution V (Simplicity First): no schema, no migrations, no query engine.

### Alternatives Considered
- **Single `journeys.json`**: Simpler to read/write but becomes unwieldy as journeys grow;
  partial writes risk data corruption.
- **SQLite**: Easy migration later (covered by the data access abstraction); too early to add
  for a prototype with simple access patterns.

---

## 4. Data Access Abstraction

### Decision
Two repository interfaces: `IJourneyRepository` and `IConceptRepository`. File-based
implementations in `Storage/FileSystem/`. Interface implementations are registered in DI,
allowing a future `Storage/Sqlite/` implementation to be swapped at startup.

### Rationale
- Minimal surface area: two interfaces, five methods each.
- Explicit user requirement (spec clarification Q2).
- No ORM, no query builder — direct file I/O in the FileSystem implementations.

---

## 5. AG-UI Protocol & Streaming

### Decision
Use the **AG-UI protocol** (https://docs.ag-ui.com) with the **Microsoft Agent Framework .NET**
(https://dojo.ag-ui.com/microsoft-agent-framework-dotnet) for the server-side agent runtime.
Blazor components consume streaming output via `IAsyncEnumerable<string>` — no CopilotKit
or JavaScript framework involved.

### Rationale
- AG-UI is a transport-agnostic open standard for AI agent → UI event communication:
  `RunStarted`, `TextMessageChunk`, `ToolCallStart`, `ToolCallEnd`, `RunFinished`, etc.
- MAF .NET connects MEAI providers to the AG-UI event protocol server-side, producing a stream
  of typed events without custom SSE wiring.
- In Blazor Server, the component subscribes to an `IAsyncEnumerable<string>` exposed by
  `ConceptService`; each chunk triggers `StateHasChanged()` to update the panel in real time.
  SignalR (already present for Blazor Server) carries the diffs to the browser automatically.
- The "Loading" ExplorationStatus spans the period from `RunStarted` to `RunFinished`.

### CopilotKit — Not Used
CopilotKit (https://docs.copilotkit.ai) is a **React/JavaScript** framework that consumes AG-UI
events on the frontend. It does not apply to a Blazor Server application. Its documentation is
useful for understanding the AG-UI protocol and MAF wiring patterns, but none of its packages
are added to this project.

### Architecture Impact
Content generation flow in Blazor Server:

```
User selects concept
  → ConceptService.ExploreConceptAsync()
      → MAF agent run starts (AG-UI RunStarted)
      → IAsyncEnumerable<string> yielded per TextMessageChunk
          → ConceptPanel awaits each chunk, appends to display, calls StateHasChanged()
      → AG-UI RunFinished
  → Concept transitions to Reading, content saved to file
```

### Package Names (confirmed)

| Package | Version | Purpose |
|---------|---------|---------|
| `Microsoft.Agents.AI` | 1.10.0 | MAF core — agent building and orchestration |
| `Microsoft.Agents.AI.AGUI` | 1.10.0-preview.260610.1 | AG-UI protocol client |
| `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` | 1.10.0-preview.260610.1 | ASP.NET Core / Blazor Server AG-UI hosting |
| `Microsoft.Extensions.AI` | 10.7.0 | `IChatClient` abstraction |
| `Microsoft.Extensions.AI.OpenAI` | 10.7.0 | OpenAI adapter |
| `Anthropic.SDK` | 5.10.0 | Claude adapter |
| `Google_GenerativeAI.Microsoft` | 3.6.6 | Gemini adapter (wraps Google's official SDK) |
| `MudBlazor` | 9.5.0 | UI components including TreeView |

### Alternatives Considered
- **Simple async/await, no streaming**: UX is poor — concept stays "Loading" with no visible
  progress for 10–30 seconds.
- **CopilotKit + React frontend**: Would require replacing Blazor with a React SPA. Rejected —
  user explicitly chose to keep Blazor Server.
- **Custom SSE endpoint**: Equivalent complexity without the standard protocol structure.

### Build-vs-Buy Note (Constitution IV)
MAF .NET + AG-UI are non-duplicative with MEAI: MEAI abstracts the provider call; AG-UI/MAF
provides the streaming event lifecycle. The `IAsyncEnumerable<string>` bridge to Blazor is
~10 lines in `ConceptService` — no additional library needed for the Blazor side.

---

## 6. AI Provider Configuration

### Decision
Provider name and API key stored in `data/settings.json` (outside source control).
The Settings page reads and writes this file via a dedicated `ISettingsRepository`.

### Rationale
- Keeps API keys out of `appsettings.json` (which may be committed to git).
- The Settings page provides a UI to change provider without editing files.
- `data/` should be added to `.gitignore`.
