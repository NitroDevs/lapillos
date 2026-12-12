# Lapillos

A local, single-user app for exploring topics on a map. Name a Concept, read about it, then follow what
it touches: the map grows as you go.

See [CONTEXT.md](CONTEXT.md) for the vocabulary used in the code and this document.

## Getting started

You need the .NET 11 SDK, Node 24 or later, and an OpenAI API key.

Save the key once. It is stored in .NET user secrets, outside this repo:

```powershell
dotnet user-secrets set "OpenAI:ApiKey" (Read-Host "OpenAI key" -MaskInput) --id lapillos
```

Install the web packages once:

```powershell
npm --prefix src/web install
```

Then run the server and the web app, each in its own terminal, and open http://localhost:5183:

```powershell
dotnet run --project src/Lapillos
```

```powershell
npm --prefix src/web run dev
```

The model is set by `OpenAI:Model` in `src/Lapillos/appsettings.json`. Each explored Concept makes two
paid API calls. Journeys are saved as they grow. A Concept
that is being written is finished and saved even if you close the page.

## Getting around

- Click a Related Topic to explore it. Ctrl-click explores it while you keep reading.
- Wheel over the text scrolls it. Wheel over the ground zooms, and dragging pans.
- Arrow keys point, Enter opens, Esc steps back to the text and then to the whole map.
- Backspace returns to the previous Concept, F shows the whole map, C toggles Cross-links.
- The small arc and number on a Concept count its Cross-links. Point at it, by pointer or arrow keys, to
  bring them forward while the rest of the map dims.
- On the whole map, Esc or a click on the ground lets go, so that the map shows evenly again.

## Layout

```
src/Lapillos/         ASP.NET Core server. Saves journeys, and streams a Concept as one JSON event per line.
  ConceptGenerator    Prompts, and the rules for what reaches the map
  ILanguageModel      The seam to the AI provider, implemented for OpenAI
src/web/              React and React Flow
  src/ai.ts           Client for the endpoint
  src/journey.ts      The Knowledge Journey and its changes
  src/layout.ts       Where every Concept goes
tests/Lapillos.Tests  Server tests, using a fake model
```

## Database

The server creates `src/Lapillos/data/lapillos.db` (SQLite, ignored by git) when it starts, and brings it up to
date with the migrations in `src/Lapillos/Migrations`. That file holds every
journey, and nothing backs it up yet. To copy it, stop the server first.

After changing a stored class, add a migration:

```powershell
dotnet tool restore
dotnet ef migrations add NameOfTheChange --project src/Lapillos
```

## Tests

```powershell
dotnet test
```

```powershell
npm --prefix src/web test
```
