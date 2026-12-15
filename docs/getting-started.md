# Getting started

The step-by-step version of the README's quick start, with ways to try the app at no cost.

## What you need

- The .NET 11 SDK, 11.0.101 or a later patch
- Node 26, 26.15.0 or later
- An API key for one AI provider: OpenAI, Anthropic or Gemini. To try the app without one, see
  [Trying it without a key](#trying-it-without-a-key).

## 1. Save a key

Keys are kept in .NET user secrets, outside this repo. For OpenAI, the provider used by default:

```powershell
dotnet user-secrets set "OpenAI:ApiKey" (Read-Host "OpenAI key" -MaskInput) --id lapillos
```

To write with Anthropic or Gemini instead, save that provider's key and choose it, as in
[AI providers](ai-providers.md). You can save keys for several providers and switch between them while the app runs.

## 2. Install the web packages

Once:

```powershell
npm --prefix src/web install
```

## 3. Run it

Run the server and the web app, each in its own terminal, then open http://localhost:5183:

```powershell
dotnet run --project src/Lapillos
```

```powershell
npm --prefix src/web run dev
```

### Or both at once, with Aspire

```powershell
dotnet run --project src/Lapillos.AppHost
```

[Aspire](https://aspire.dev) starts the server and the web app together, on the same ports, and prints the address of
its dashboard, http://localhost:15180 with a sign-in token, where each one's console log is. The server reads the same
settings and user secrets as when it runs on its own. Aspire doesn't install the web packages on every start:
`web-installer`, in the dashboard, runs `npm ci` when you start it. Stop both with Ctrl+C.

The web app starts once the server answers at `/health`, and the dashboard shows each one healthy once it answers.
With the [Aspire CLI](https://aspire.dev), `aspire start` runs them in the background from the repository's root,
`aspire wait web` waits until the whole app is ready, and `aspire stop` stops it. `aspire.config.json` turns off the
CLI's watch mode for this repository, as the server fails to start under it.

Each explored Concept makes two paid API calls. Journeys are saved as they grow. A Concept that is being written is
finished and saved even if you close the page. To keep spending in check, see [Costs and limits](costs-and-limits.md).

## Trying it without a key

Start the server with the scripted model instead. It writes the same few sentences for every Concept, and offers
Related Topics from a fixed list, at no cost:

```powershell
dotnet run --project src/Lapillos -- --LanguageModel Scripted
```

Add `--Wikipedia:Scripted true` as well to try Use Wikipedia without going online: it gives the same two passages for
every Concept, and the scripted model cites the first. `--Zotero:Scripted true` does the same for
[Use my Zotero library](sources.md#zotero), with one made-up paper.

To try switching models, and what happens when a provider runs out of credit, add `--Scripted:Spare true`. See
[Trying the switch without a key](ai-providers.md#trying-the-switch-without-a-key).

## One process, as when deployed

Once the web app is built, the server serves it too, so no Vite dev server is needed. This is how the app runs once
deployed:

```powershell
npm --prefix src/web run build
dotnet run --project src/Lapillos -- --webroot ../web/dist
```

Then open http://localhost:5180. The server serves the web app only when its web root holds an `index.html`: `wwwroot`
next to the server, or the folder given by `--webroot`. Otherwise it answers only under `/api`, as in development.

## Next

- [Using the app](using-the-app.md): getting around the map, the library, goals, the Chat, sharing journeys
- [Sources](sources.md): writing from Wikipedia, your Zotero library, trusted websites and MCP servers
- [Sign-in and sharing](sign-in-and-sharing.md): inviting others, and how they sign in
- [Development](development.md): the code's layout, the database, tests and package rules
