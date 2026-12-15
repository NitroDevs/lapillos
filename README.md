<img src="src/web/public/favicon.svg" width="72" alt="" />

# Lapillos

A self-hosted app for exploring topics on a map. Name a Concept, read about it, then follow what it touches: the map
grows as you go.

Run it for yourself alone, with no sign-in, or invite a few people. Invited People sign in with one-time links, or
through Cloudflare Access. Admins choose the AI models and manage People; readers make and read their own journeys.
Invites and sign-in links can be emailed through Resend, Postmark or any SMTP server. Sharing journeys with others and
public links are still to come.

![The Concept "Coffee" open as a card, with the Wikipedia article's photo of two cups of coffee above its text, and Caffeine, Shade-grown coffee, Coffee roasting, Sufism and Yemen as coloured stones around it](docs/screenshots/reading.png)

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

Or run both at once with Aspire, which also shows their logs in a dashboard: `dotnet run --project src/Lapillos.AppHost`.

Open http://localhost:5183. No key? Run the server with `-- --LanguageModel Scripted` to try it at no cost.

[Getting started](docs/getting-started.md) goes through it step by step, with Anthropic or Gemini in place of OpenAI.

## What it looks like

**The whole map.** Each stone is a Concept you explored, joined to the one it came from. The dashed lines are
Cross-links, which the AI finds between Concepts on different paths. Yemen says "Yours": it was highlighted in the
text, not suggested by the AI.

![The map of the Coffee journey: eight stones on two sides of Coffee, with dashed Cross-links between Caffeine, Coffee roasting, Agroforestry, Coffee leaf rust and Coffee](docs/screenshots/map.png)

**Asking a question.** The answer joins the text, under the question.

![The Coffee card scrolled to the question "Why was coffee banned in some places?" and its answer, about Charles II and Frederick the Great](docs/screenshots/question.png)

**Checking a source.** In a journey that uses Wikipedia, a number after a sentence shows what it draws on.

![The Concept "Magna Carta" with a citation open: a note below the sentence quotes the Wikipedia passage it draws on](docs/screenshots/citation.png)

**Replay.** How the map grew, one step at a time.

![The Coffee journey part way through its replay: five stones, and "You opened Shade-grown coffee, step 7 of 11"](docs/screenshots/replay.png)

**The library.** Every journey is kept, by subject and by when you last added to it.

![The library: thirteen journeys under Today, Past week and earlier, with a list of subjects on the left](docs/screenshots/library.png)

**On a phone.** The text fills the screen, and Related Topics follow it.

<p>
  <img src="docs/screenshots/phone-reading.png" width="32%" alt="The Concept Black holes on a phone, filling the screen" />
  <img src="docs/screenshots/phone-topics.png" width="32%" alt="The end of the same text, with Related Topics such as Stellar core collapse and Gravitational waves listed as buttons, some with For later" />
  <img src="docs/screenshots/phone-library.png" width="32%" alt="The library on a phone, with dropdowns for subject, age and order" />
</p>

<sub>The journeys are samples, written by the app. The passage quoted from Wikipedia's article
[Magna Carta](https://en.wikipedia.org/wiki/Magna_Carta) is under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The photo of coffee, from Wikipedia's article
[Coffee](https://en.wikipedia.org/wiki/Coffee), is by Bex Walton, under
[CC BY 2.0](https://creativecommons.org/licenses/by/2.0/). [Development](docs/development.md#screenshots) says how to
take them again.</sub>

## Documentation

| | |
| --- | --- |
| [Getting started](docs/getting-started.md) | Setup step by step, trying it without a key, and running it as one process |
| [Using the app](docs/using-the-app.md) | Getting around the map, the library, exporting journeys, and People and signing in |
| [AI providers](docs/ai-providers.md) | OpenAI, Anthropic and Gemini, switching while it runs, and running out of credit |
| [Sources](docs/sources.md) | Writing from Wikipedia, your Zotero library, Kentico's documentation, code repositories, trusted websites and MCP servers, and your Plex library |
| [Costs and limits](docs/costs-and-limits.md) | The writing limit, spend limits at the provider, and what each call cost |
| [Security](docs/security.md) | Keys, requests from other sites, text from outside, and the server's Access check |
| [Deploying](docs/deploying.md) | One container on Fly.io behind Cloudflare Access |
| [Hosting at home](docs/hosting-at-home.md) | Docker Compose on a home network, copies by hand, and upgrades |
| [Database versions](docs/database-versions.md) | What the server does with a database from another version, and the setting for servers with nobody to ask |
| [Copies of the database](docs/backups.md) | Daily copies in Cloudflare R2 or other S3-compatible storage, and putting one back |
| [Development](docs/development.md) | The code's layout, the database, tests, and the rules for packages |
| [Sign-in and sharing](docs/sign-in-and-sharing.md) | Sign-in modes, invites, roles and one-time links, which are built, and the plan for email, sharing and public links |
| [Ideas](docs/ideas.md) | Plans and ideas not built yet, such as Plex posters and more code repositories |

[CONTEXT.md](CONTEXT.md) explains the vocabulary used in the app, the code and these documents.
