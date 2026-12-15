# Development

See [CONTEXT.md](../CONTEXT.md) for the vocabulary used in the code, and [docs/adr](adr) for decisions made.

## Layout

```
src/Lapillos/         ASP.NET Core server. Saves journeys, and streams a Concept as one JSON event per line.
  ConceptGenerator    Prompts, and the rules for what reaches the map
  Citations           Keeps only citations of passages the server handed out, even as the text streams
  JourneyHistory      When everything came to the map, for a replay
  ConceptSearch       Keyword search across journeys, by name, other names, summary and text, with SQLite FTS5
  JourneyExport       A whole journey as one readable JSON file
  JourneyImport       Reads an exported journey, checking everything in it, into a new journey
  ConceptVersions     The versions of a Concept's text, kept when it is written afresh
  DatabaseVersion     The version stamped on the database and journey files, and what to do with a database of another
  People              People, invites and sessions, and the tokens in links and cookies
  SignIn              Who each request is, in each sign-in mode, the setup link, and the sign-in api
  Readers             The rules for a reader's name
  LapillosApp         The whole server, built from configuration, so that tests can run it
  WritingLimit        How much the model may be asked to write, at once and in an hour, by everyone and by each Person
  WebApp              Serves the built web app, when there is one
  ILanguageModel      The seam to the AI provider
  LanguageModels      The providers with a key, from the settings
  ChatClientLanguageModel  Writes with any provider through Microsoft.Extensions.AI's IChatClient
  ModelChoice         The providers that can write, which one does now, and the checks before switching
  ModelEndpoints      Lists the providers, switches between them, and checks one again
  Spending            Prices from the settings, and what each call to the AI used and cost
  AnthropicProvider   Anthropic's Claude, on ChatClientLanguageModel
  Gemini              Google's Gemini, on ChatClientLanguageModel
  OpenAiProvider      OpenAI, on ChatClientLanguageModel
  ScriptedLanguageModel  Writes the same text for every Concept, for trying and testing the app without a key
  Wikipedia           Searches Wikipedia and numbers the passages the model writes from
  ScriptedWikipedia   Gives the same passages for every Concept, for trying and testing without going online
  Zotero              Searches the reader's Zotero library and numbers the passages the model writes from
  ScriptedZotero      Gives one made-up paper for every Concept, for trying and testing without a library
  Sources             ISource and its manifest, the catalog of Sources, and which the server can read
  BuiltInSources      Wikipedia and Zotero as Sources
  KenticoDocs         Kentico's documentation as a Source, through its MCP server
  McpTools            A small MCP client that calls only the tools a Source allows
  CloudflareAccess    Checks Access's token on every request, and says when the reader has to sign in again
  OffsiteBackup       Copies of the database, kept in S3-compatible storage such as R2
  StorageBucket       Just enough of S3's API for those copies, signed with Signature Version 4
src/Lapillos.AppHost/ Aspire's AppHost: runs the server and the web app together on this machine, with a dashboard
src/web/              React and React Flow
  src/ai.ts           Client for the endpoints
  src/citations.ts    Citations in the text, what they cite, and the line saying what was used
  src/Sources.tsx     The note a citation opens, and the list of Sources
  src/Models.tsx      The AI models dialog: which provider writes, switching, and checking again
  src/journey.ts      The Knowledge Journey and its changes
  src/layout.ts       Where every Concept goes
  src/history.ts      The steps of a replay, and the journey as it was at each
  e2e/                End-to-end tests in a browser, with Playwright
  screenshots/        Takes the README's screenshots, of sample journeys the AI writes
tests/Lapillos.Tests  Server tests, using a fake model
deploy/               What runs inside the container, and the check of a built image
Dockerfile, fly.toml  The deployable image, and how Fly runs it
compose.yaml          Running the image on a home network, with .env.example for its settings
```

## Database

The server creates `src/Lapillos/data/lapillos.db` (SQLite, ignored by git), or `/data/lapillos.db` in the container
(see [Where the journeys are kept](hosting-at-home.md#where-the-journeys-are-kept)), when it starts, from the migration
in `src/Lapillos/Migrations`. `--Database:Path` names another file. That file holds every journey, and nothing backs it
up yet. To copy it, stop the server first.

The database is stamped with a version, the same number as an exported journey file's, and the server uses a
database only of the version it reads. One of another version is left as it is until the reader deletes or renames it,
as [Database versions](database-versions.md) describes. `DatabaseVersion.cs` holds the number, the check and the choice.

Until the app is deployed, saved journeys are disposable, and there is only ever one migration. A change to what is
stored replaces it, with no way to upgrade an existing database, and raises the version. After pulling such a change,
the server waits for you to choose, in the web app or with the api, rather than you deleting the database by hand.

To change what is stored, replace the migration:

```powershell
dotnet tool restore
Remove-Item -Recurse src/Lapillos/Migrations
dotnet ef migrations add CreateJourneys --project src/Lapillos -- --LanguageModel Scripted
```

Then raise `DataVersion.Current`, and add the new version to `Layouts` in `DatabaseVersionTests` with the hash the test
gives. The test fails until both are done, so that a database of the old layout is never taken for one of the new. A
change to the journey file's shape raises the version too, and `JourneyImport` has to read files of the versions before.
The end-to-end test of exporting checks the file's version, so raise it in `src/web/e2e/journeys.spec.ts` too.

Once databases have to be kept, a change gets a new migration beside the old ones, and an upgrade from the version
before: a step in `DatabaseUpgrades`, under the version it starts from, registered in `LapillosApp`. The server runs
the steps in turn on a copy of the database, stamps each version as it goes, and only then puts the copy in place,
keeping the database before it renamed beside it.

`--LanguageModel Scripted` lets the server be built without a provider's key.

The search table is not part of EF Core's model, so the generated migration leaves it out. Put the `ConceptSearch`
statements back, at the end of `Up` and the start of `Down`: `git diff` shows them. The search tests fail without them.
`LapillosDb.IndexAsync` keeps the search table up to date, not triggers: some SQLite migrations rebuild a table by
dropping it, and dropping a table drops its triggers.

Store times as UTC `DateTime`, not `DateTimeOffset`: EF Core can't sort or compare `DateTimeOffset` in SQLite. The
database has to be on a local disk, never a network share, as SQLite's write-ahead log doesn't work over one, and only
one server may use it at a time ([ADR 0001](adr/0001-relational-sqlite-ef-core.md)).

## Tests

```powershell
dotnet test
```

```powershell
npm --prefix src/web test
```

The server tests never go online: Wikipedia's and Zotero's answers are written by hand, in the shape of their APIs.
Gemini's tests replace its connection with one that records each request and gives a saved answer, so they need no
key.

The end-to-end tests click through the app in a headless Chromium, with the scripted model and its spare, scripted
Wikipedia and a scripted Zotero library. They start their own server and web app on ports 5180 and 5183, so stop any
you have running first, and use a new database each run, in the temp folder. Install Chromium once, then run them:

```powershell
npm --prefix src/web exec -- playwright install chromium
npm --prefix src/web run e2e
```

The test of the content security policy runs against the built web app, which the server on port 5180 serves. Run
`npm --prefix src/web run build` first, or that test is skipped.

GitHub Actions runs every check, these included, on each push to any branch and on pull requests. Each run keeps the Playwright report
and screenshots as an artifact named `playwright`.

### Checking the writing by hand

The tests can't tell whether a real model writes well. Before offering a new provider, model or Source, explore about
20 Concepts with it, ambiguous and obscure names among them, and check by hand that:

- text starts within about 3.5 seconds, and a Source answers within its 3 seconds;
- the Related Topics read as well as with the provider used before;
- citations keep the `[n]` form, and at least 9 in 10 of them support their sentence.

**Costs**, in the Menu, then shows what those Concepts really cost.

## Linting and formatting

Both halves are linted and formatted by rules kept in the repository, and GitHub Actions fails on anything they find.

```powershell
dotnet build Lapillos.slnx -warnaserror
dotnet format Lapillos.slnx --verify-no-changes
npm --prefix src/web run lint
npm --prefix src/web run format:check
```

- **C#**: `.editorconfig` holds the style, naming and analyzer rules, from the
  [repo template](https://github.com/Kentico/repo-template-xperience), with the few this code turns off at its end, each
  with its reason. SonarAnalyzer.CSharp runs in every build. `dotnet format Lapillos.slnx` fixes what it can; read its
  changes before keeping them, as some of its fixes change what code does (see the comments in `.editorconfig`). EF
  Core's migrations are generated code, which `src/Lapillos/Migrations/.editorconfig` leaves alone.
- **TypeScript**: oxlint, with its rules in `src/web/.oxlintrc.json`, as ESLint's typescript-eslint doesn't yet work
  with TypeScript 7 ([#5](https://github.com/NitroDevs/lapillos/issues/5)). Its type-aware rules, which read the types as typescript-eslint's would, come from `oxlint-tsgolint`, built on TypeScript 7 itself. `npm --prefix src/web run lint:fix` fixes
  what it can. Prettier formats the web app: `npm --prefix src/web run format`.
## Screenshots

The screenshots in the README and in [Using the app](using-the-app.md) and [Costs and limits](costs-and-limits.md) are
taken by a script, with Playwright:

```powershell
npm --prefix src/web run screenshots
```

It shows the sample journeys listed in `src/web/screenshots/samples.mjs`, and writes the pictures to `docs/screenshots`.
The AI writes those journeys, with the provider and key the server is set up with, about 40 Concepts for a few cents.
They are kept in `src/Lapillos/data/showcase.db`, which git ignores, so later runs reuse them and cost nothing. The
script writes them again only when that file is missing, when the database's migration has changed, or when asked:

```powershell
npm --prefix src/web run screenshots -- --build
```

The screenshots are taken from a copy, with the scripted model, so nothing is written then. The copy's dates are moved
so that the newest journey was last added to a minute ago. The copy runs with sign-in on, in Links mode: the script
takes the setup link from the server's log as Robin, who so owns the samples, then invites Bea and Kai and leaves one
invite open, shares Coffee with everyone and turns on its public link. That way People, Share and the public page have
something to show. The script runs its own server and web app on ports 5190 and 5193, so it doesn't disturb the ones you
have running. It needs Chromium, installed as for the end-to-end tests.

To try a change to the script without paying for a build, build with the scripted model, which writes the same few
sentences everywhere, then build again for real once it works:

```powershell
$env:LanguageModel = 'Scripted'; $env:Wikipedia__Scripted = 'true'
npm --prefix src/web run screenshots -- --build
```

The AI writes different text each time, so after a new build, look at the pictures and update their descriptions and
credits to match, in the README and the other documents.

## Packages

The rules below limit what a hijacked package could do here. The tools enforce most of them.

- **Seven days old**: a new version has to have been out for 7 days (`src/web/.npmrc`, `nuget.config`,
  `.github/dependabot.yml`). NuGet applies this when it picks a version, not to one typed into a project file, so look
  at the date before typing one in.
- **Except security fixes**: a version that fixes a known vulnerability goes in at once. That is why .NET's December
  2026 release, 11.0.1, is here.
- **No scripts on install**: npm packages can't run code while being installed.
- **Exact versions**: `Directory.Packages.props` names every .NET package's exact version, for all the projects, which
  name only the package (NuGet's central package management). The lock files record every package with a hash of its
  content. The checks and the container install only what the lock files say.
- **Known vulnerabilities** fail the server's build, and the checks for both halves.
- **Actions and container images** are pinned to exact content, not to a tag that can be moved.

To add a web package, run `npm install <name>` in `src/web`. For the server, run `dotnet package add <name>` in the
project's folder, which also adds its version to `Directory.Packages.props`. Commit the lock file with the change. To
change a .NET package's version, change it in `Directory.Packages.props`, then run `dotnet restore Lapillos.slnx`.
