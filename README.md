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

To try the app without an OpenAI key, start the server with the scripted model instead. It writes the same few
sentences for every Concept, and offers Related Topics from a fixed list, at no cost:

```powershell
dotnet run --project src/Lapillos -- --LanguageModel Scripted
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
- To find something you read, search your journeys on the start page. Each result is a Concept, and opens its
  journey there. Search matches whole words and the start of the last word typed, with English word endings.
- Delete journey, under All journeys, deletes the open journey and everything in it for good, after asking.

## Layout

```
src/Lapillos/         ASP.NET Core server. Saves journeys, and streams a Concept as one JSON event per line.
  ConceptGenerator    Prompts, and the rules for what reaches the map
  ConceptSearch       Keyword search across journeys, with SQLite FTS5
  ILanguageModel      The seam to the AI provider, implemented for OpenAI
  ScriptedLanguageModel  Writes the same text for every Concept, for trying and testing the app without a key
src/web/              React and React Flow
  src/ai.ts           Client for the endpoint
  src/journey.ts      The Knowledge Journey and its changes
  src/layout.ts       Where every Concept goes
  e2e/                End-to-end tests in a browser, with Playwright
tests/Lapillos.Tests  Server tests, using a fake model
```

## Database

The server creates `src/Lapillos/data/lapillos.db` (SQLite, ignored by git) when it starts, from the migration in
`src/Lapillos/Migrations`. That file holds every journey, and nothing backs it up yet. To copy it, stop the server
first.

Until the app is deployed, saved journeys are disposable, and there is only ever one migration. A change to what is
stored replaces it, with no way to upgrade an existing database. **After pulling a change to
`src/Lapillos/Migrations`, stop the server and delete the database**, with its `-wal` and `-shm` files if they are
there:

```powershell
Remove-Item src/Lapillos/data/lapillos.db*
```

To change what is stored, replace the migration:

```powershell
dotnet tool restore
Remove-Item -Recurse src/Lapillos/Migrations
dotnet ef migrations add CreateJourneys --project src/Lapillos
```

The search table is not part of EF Core's model, so the generated migration leaves it out. Put the `ConceptSearch`
statements back, at the end of `Up` and the start of `Down`: `git diff` shows them. The search tests fail without them.

## Tests

```powershell
dotnet test
```

```powershell
npm --prefix src/web test
```

The end-to-end tests click through the app in a headless Chromium, with the scripted model. They start their own
server and web app on ports 5180 and 5183, so stop any you have running first, and use a new database each run, in the
temp folder. Install Chromium once, then run them:

```powershell
npm --prefix src/web exec -- playwright install chromium
npm --prefix src/web run e2e
```

GitHub Actions runs every check, these included, on each push to `main` and `find-and-keep-safe` and on pull requests.
Each run keeps the Playwright report and screenshots as an artifact named `playwright`.
