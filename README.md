# Lapillos

A local, single-user app for exploring topics on a map. Name a Concept, read about it, then follow what
it touches: the map grows as you go.

![The Concept "Coffee" open as a card of text, with Caffeine, Coffee roasting, Sufism and Shade-grown coffee as coloured stones around it](docs/screenshots/reading.png)

## What it looks like

**The whole map.** Each stone is a Concept you explored, joined to the one it came from. The dashed lines are
Cross-links, which the AI finds between Concepts on different paths.

![The map of the Coffee journey: eight stones on two sides of Coffee, with Cross-links to Maillard reaction and Dhikr](docs/screenshots/map.png)

**Checking a source.** In a journey that uses Wikipedia, a number after a sentence shows what it draws on.

![The Concept "Magna Carta" with a citation open: a short note below the sentence quotes the Wikipedia passage](docs/screenshots/citation.png)

**The library.** Every journey is kept, by subject and by when you last added to it.

![The library: twelve journeys under Today, Past week and earlier, with a list of subjects on the left](docs/screenshots/library.png)

**On a phone.** The text fills the screen, and Related Topics follow it.

<p>
  <img src="docs/screenshots/phone-reading.png" width="32%" alt="The Concept Black holes on a phone, filling the screen" />
  <img src="docs/screenshots/phone-topics.png" width="32%" alt="The end of the same text, with Related Topics such as Quasars listed as buttons" />
  <img src="docs/screenshots/phone-library.png" width="32%" alt="The library on a phone, with dropdowns for subject, age and order" />
</p>

<sub>The journeys are samples, written by the app. The passage quoted from Wikipedia's article
[Magna Carta](https://en.wikipedia.org/wiki/Magna_Carta) is under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).</sub>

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

Add `--Wikipedia:Scripted true` as well to try Use Wikipedia without going online: it gives the same two passages for
every Concept, and the scripted model cites the first.

The model is set by `OpenAI:Model` in `src/Lapillos/appsettings.json`. Each explored Concept makes two
paid API calls. Journeys are saved as they grow. A Concept
that is being written is finished and saved even if you close the page.

## Wikipedia

Tick **Use Wikipedia** when starting a journey to have its text written from Wikipedia. It is off by default, and a
journey keeps the choice it started with. Before each piece of text, the server searches English Wikipedia for the
Concept, leaves out disambiguation pages, and gives the model the best match's article in short numbered passages,
with the next two matches' introductions, about 12,000 characters at most. The model cites a passage by its number,
and the server removes any number it did not hand out. Select a number to see the part of the passage closest to the
sentence. That part is picked by shared words, in the browser, so it can miss: the whole passage is under Sources, below
the text, with every article cited, its address, and a link to it as it was read. The last line says what was really used.

If Wikipedia has not answered within 3 seconds, the text is written from the model alone. The last line then says why:
it took too long, couldn't be reached, or asked the app to slow down. The server's log has the details. Wikipedia is
asked one question at a time, at en.wikipedia.org only, as Wikimedia asks. It also asks clients to say who they are:
the app sends `Lapillos/0.1 (+contact)`, with the contact from `Wikipedia:Contact` in `src/Lapillos/appsettings.json`,
the project page by default. Clients that don't identify themselves are allowed far fewer requests.

Passages are Wikipedia's text, under CC BY-SA 4.0. The model is asked to put them in its own words, and each passage
shown links to its article.

## Getting around

- Click a Related Topic to explore it. Ctrl-click explores it while you keep reading. On a touch screen, and
  in the list below the text on a small one, "For later" does that.
- Ask a question below the text, and the answer joins it under your question. "Explore this as its own topic", below
  an answer or anything else you added, opens a Concept about it, and leads back to that one from then on.
- Select words in the text to explore them as a Concept of their own. Ctrl-click explores them while you keep reading.
  The words stay marked and lead to that Concept. Stones that were your idea, not the AI's, say "Yours".
- Wheel over the text scrolls it. Wheel over the ground zooms, and dragging pans.
- Arrow keys point, Enter opens, Esc steps back to the text and then to the whole map.
- Backspace returns to the previous Concept, F shows the whole map, C toggles Cross-links, A toggles
  Age: how long ago you explored each Concept, in place of its summary.
- The small arc and number on a Concept count its Cross-links. Point at it, by pointer or arrow keys, to
  bring them forward while the rest of the map dims.
- Replay, on the whole map, shows how the map grew and where you were at each step. It plays by itself, unless your system
  asks for less motion. Drag the slider or use the left and right arrows to step, Space to play or pause, and Esc to
  leave. Click a stone to open it.
- On the whole map, Esc or a click on the ground lets go, so that the map shows evenly again.
- All journeys opens the library: every journey, by subject and by when you last added to it. The AI picks the subject
  from the starting Concept. The order "Longest untouched first" brings back what you may have forgotten.
- To find something you read, search in the library. Each result is a Concept, and opens its journey there. Search
  matches whole words and the start of the last word typed, with English word endings.
- Export journey, under All journeys, downloads the open journey as one JSON file, `lapillos-<name>-<date>.json`: every
  Concept with all its text, the Wikipedia passages each Section cites, and the Cross-links. Related Topics not yet
  explored are in it too, without text. It is meant to be kept and read, and cannot be imported.
- Delete journey, under All journeys, deletes the open journey and everything in it for good, after asking.
- A small number after a sentence is a citation, in a journey that uses Wikipedia. Select it for a look at what
  the sentence draws on. Sources, below the text, lists every article and passage cited.
- On a phone the open Concept fills the screen, with its Related Topics listed below the text. Map shows the stones
  around it.

## Layout

```
src/Lapillos/         ASP.NET Core server. Saves journeys, and streams a Concept as one JSON event per line.
  ConceptGenerator    Prompts, and the rules for what reaches the map
  Citations           Keeps only citations of passages the server handed out, even as the text streams
  JourneyHistory      When everything came to the map, for a replay
  ConceptSearch       Keyword search across journeys, with SQLite FTS5
  JourneyExport       A whole journey as one readable JSON file
  ILanguageModel      The seam to the AI provider, implemented for OpenAI
  ScriptedLanguageModel  Writes the same text for every Concept, for trying and testing the app without a key
  Wikipedia           Searches Wikipedia and numbers the passages the model writes from
  ScriptedWikipedia   Gives the same passages for every Concept, for trying and testing without going online
src/web/              React and React Flow
  src/ai.ts           Client for the endpoint
  src/citations.ts    Citations in the text, what they cite, and the line saying what was used
  src/Sources.tsx     The note a citation opens, and the list of Sources
  src/journey.ts      The Knowledge Journey and its changes
  src/layout.ts       Where every Concept goes
  src/history.ts      The steps of a replay, and the journey as it was at each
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

The server tests never go online: Wikipedia's answers are written by hand, in the shape of its API.

The end-to-end tests click through the app in a headless Chromium, with the scripted model and scripted Wikipedia. They start their own
server and web app on ports 5180 and 5183, so stop any you have running first, and use a new database each run, in the
temp folder. Install Chromium once, then run them:

```powershell
npm --prefix src/web exec -- playwright install chromium
npm --prefix src/web run e2e
```

GitHub Actions runs every check, these included, on each push to `main`, `find-and-keep-safe`, `wikipedia-sources` and `export`,
and on pull requests.
Each run keeps the Playwright report and screenshots as an artifact named `playwright`.
