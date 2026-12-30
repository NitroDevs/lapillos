<img src="src/web/public/favicon.svg" width="72" alt="" />

# Lapillos

A self-hosted app for exploring topics on a map. Name a Concept, read about it, then follow what it touches: the map
grows as you go.

The AI writes each Concept from Sources you choose, such as Wikipedia, your Zotero library, websites or MCP servers you
trust, and cites them sentence by sentence. Ask questions and the answers join the text. Select words to explore them
next, or chat about a Concept beside the map without changing it. Give a journey a goal, and the AI keeps it in mind as
the map grows.

Run it for yourself alone, with no sign-in, or invite a few people. They sign in with one-time links, passkeys or
Cloudflare Access. Share a journey with everyone to read or to add to, or send a public link to someone without a
sign-in. Admins choose the AI provider (OpenAI, Anthropic or Gemini), manage People and see what every call cost.

![The Concept "Coffee" open as a card, with the Wikipedia article's photo of a latte and a black coffee above its text, and Caffeine, Shade-grown coffee, Coffee roasting, Mocha and Yemen as coloured stones around it](docs/screenshots/reading.webp)

## Quick start

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download), [Node 26](https://nodejs.org), and an OpenAI API
key. Save the key, install the web packages, then run the server and the web app, each in its own terminal:

```powershell
dotnet user-secrets set "OpenAI:ApiKey" (Read-Host "OpenAI key" -MaskInput) --id lapillos
npm --prefix src/web install
```

```powershell
dotnet run --project src/Lapillos
```

```powershell
npm --prefix src/web run dev
```

Or run both at once with Aspire, which also shows their logs in a dashboard: `aspire start` from the repository's
root with the [Aspire CLI](https://aspire.dev), or `dotnet run --project src/Lapillos.AppHost`.

Open http://localhost:5183. No key? Run the server with `-- --LanguageModel Scripted` to try it at no cost.

New to it? **Try the example journey**, on the start page, explains the app in a journey of its own.

[Getting started](docs/getting-started.md) goes through it step by step, with Anthropic or Gemini in place of OpenAI.

## What it looks like

**The whole map.** Each stone is a Concept, joined to the one it came from. The dashed line is a Cross-link, which the
AI finds between Concepts on different paths. Yemen says "Yours": it was highlighted in the text, not suggested by the
AI.

![The map of the Coffee journey: Coffee in the middle, with Decaffeination, Shade-grown coffee, Agroforestry and Coffee berry borer on one side, Espresso, Sufism and Yemen on the other, and a dashed Cross-link from Coffee berry borer to Coffee](docs/screenshots/map.webp)

**Asking a question.** The answer joins the text, under the question.

![The Coffee card scrolled to the question "Why was coffee banned in some places?" and its answer, about Charles II and Frederick the Great, with citations](docs/screenshots/question.webp)

**Checking a source.** A number after a sentence shows what it draws on.

![The Concept "Magna Carta" with a citation open: a note below the sentence quotes the Wikipedia passage it draws on, with Read the whole passage and Open on Wikipedia](docs/screenshots/citation.webp)

**Chatting about a Concept.** A conversation beside the map, which only you see. Nothing said there joins the text.

![The Coffee card beside a Chat panel, where the reader asks "Does a darker roast have more caffeine?" and the reply explains that it depends on how the coffee is measured](docs/screenshots/chat.webp)

**Starting with a goal.** Choose the Sources, and say what the journey is for.

![The start page with "Volcanoes" typed in, and the goal "Plan a trip to see one erupting safely" below it](docs/screenshots/start.webp)

**Replay.** How the map grew, one step at a time.

![The Coffee journey part way through its replay, with the stones explored so far](docs/screenshots/replay.webp)

**The Timeline.** A journey with dates, seen by when it all happened. Agents add the dates.

![The Timeline of the Magna Carta journey: a ribbon of time winding down the page from 1100 to 1297, in a colour for each era, beside a list of its events](docs/screenshots/timeline.webp)

**The library.** Every journey is kept, by subject and by when you last added to it, with those shared with you apart.

![The library: Your journeys, with Mine, Shared with me and Archived, a list of subjects, and journeys under Today and Past week](docs/screenshots/library.webp)

**Sharing.** With everyone to read or to add to, and by a public link.

![The Share dialog for Coffee: everyone can read it and add to it, and its public link with Copy link and Turn off](docs/screenshots/share.webp)

**People.** Admins invite people as readers or admins, and see what each has cost.

![The People page: Robin, Bea and Kai, each with their role, and below them the invites, waiting and used](docs/screenshots/people.webp)

**On a phone.** The text fills the screen, and Related Topics follow it.

<p>
  <img src="docs/screenshots/phone-reading.webp" width="32%" alt="The Concept Black holes on a phone, filling the screen" />
  <img src="docs/screenshots/phone-topics.webp" width="32%" alt="The end of the same text, with Related Topics listed as buttons below it" />
  <img src="docs/screenshots/phone-library.webp" width="32%" alt="The library on a phone, with dropdowns for subject, age and order" />
</p>

<sub>The journeys are samples, written by the app, and the People are made up. The passage quoted from Wikipedia's
article [Magna Carta](https://en.wikipedia.org/wiki/Magna_Carta) is under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The photo of coffee, from Wikipedia's article
[Coffee](https://en.wikipedia.org/wiki/Coffee), is by Bex Walton, under
[CC BY 2.0](https://creativecommons.org/licenses/by/2.0/). [Development](docs/development.md#screenshots) says how to
take them again.</sub>

## Documentation

| | |
| --- | --- |
| [Getting started](docs/getting-started.md) | Setup step by step, trying it without a key, and running it as one process |
| [Using the app](docs/using-the-app.md) | The map and the library, goals, the Chat, archiving, exporting, sharing, and People and signing in |
| [Design language](docs/design-language.md) | How the app looks and behaves, which pattern to use for what, and [a specimen](docs/design-specimen.html) to open in a browser |
| [Asset rules](docs/asset-rules.md) | Who sees, copies, exports and imports an image, PDF, Diagram or map, with examples |
| [AI providers](docs/ai-providers.md) | OpenAI, Anthropic and Gemini, switching while it runs, and running out of credit |
| [Sources](docs/sources.md) | Writing from Wikipedia, your Zotero library, Kentico's documentation, trusted websites and MCP servers, code repositories, films and TV, and your Plex library |
| [Costs and limits](docs/costs-and-limits.md) | The writing limit, spend limits at the provider, and what each call cost |
| [Security](docs/security.md) | Keys, requests from other sites, text from outside, and the server's Access check |
| [Deploying](docs/deploying.md) | One container on Fly.io, behind Cloudflare's proxy with invite-only sign-in, or through a tunnel and Access |
| [Hosting at home](docs/hosting-at-home.md) | Docker Compose on a home network, copies by hand, and upgrades |
| [Database versions](docs/database-versions.md) | What the server does with a database from another version, and the setting for servers with nobody to ask |
| [Copies of the database](docs/backups.md) | Daily copies of it and the images and PDFs in Cloudflare R2 or other S3-compatible storage, and putting one back |
| [Development](docs/development.md) | The code's layout, the database, tests, screenshots and the rules for packages |
| [Lapillos as an MCP server](docs/mcp-server.md) | Agent tokens, and the tools agents use to read journeys and build them |
| [Exploring with your own agent](docs/explore-with-your-own-agent.md) | Explore in the app, written by the agent in the chat you have open |
| [Sign-in and sharing](docs/sign-in-and-sharing.md) | Sign-in modes, invites, roles, links, passkeys, email, sharing, public links and locking |
| [Ideas](docs/ideas.md) | Plans and ideas not built yet, such as Plex posters and more for the Chat |
| [Decisions](docs/adr) | Why things are as they are, one record each |

[CONTEXT.md](CONTEXT.md) explains the vocabulary used in the app, the code and these documents.
