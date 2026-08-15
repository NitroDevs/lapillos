# Concept Explorer

A local, single-user app for exploring topics by generating AI content for a concept and
branching into related topics, building a navigable tree of everything explored.

See [CONTEXT.md](CONTEXT.md) for the domain vocabulary (Knowledge Journey, Concept, Exploration
Status, Related Topic, Connection, Asset, Source) used throughout the code and this doc.

## Stack

- .NET 10 / ASP.NET Core, Blazor (server-rendered, MudBlazor components)
- [Microsoft.Extensions.AI](https://github.com/dotnet/extensions) as the chat-client abstraction,
  backed by Anthropic Claude, OpenAI, or Google Gemini (pick one, see Configuration)
- File-based storage — no database. Knowledge Journeys and settings are persisted as JSON under
  `data/`

## Getting started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- An API key for at least one supported AI provider: Anthropic Claude, OpenAI, or Google Gemini

### Configure

The app reads its provider and API key from `data/settings.json`, which is gitignored (it holds
your API key — never commit it). Copy the example and fill in your key:

```powershell
Copy-Item data/settings.example.json data/settings.json
```

Then edit `data/settings.json`:

```json
{
  "Provider": "Claude",
  "ApiKey": "your-api-key-here"
}
```

`Provider` is one of `Claude`, `OpenAI`, or `Gemini`.

### Run

```powershell
dotnet run --project src/ConceptExplorer
```

The app launches at `http://localhost:5140`.

## Project layout

```
src/ConceptExplorer/
├── AI/            # IConceptContentGenerator abstraction + per-provider implementations
├── Components/    # Blazor pages, layout, shared components
├── Domain/        # KnowledgeJourney, Concept, Asset, Source, Enums
├── Services/      # ConceptService, JourneyService
└── Storage/       # Repository interfaces + file-system-backed implementations
data/              # Runtime data (journeys, settings) — gitignored
```

## Development

This project is in an exploration/prototype phase — see [CLAUDE.md](CLAUDE.md) for the
project's working principles (prototype velocity, commit discipline, ubiquitous language) and
how AI-assisted development is set up for this repo.
