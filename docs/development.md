# Development

See [CONTEXT.md](../CONTEXT.md) for the vocabulary used in the code, and [docs/adr](adr) for decisions made.

## Layout

```
src/Lapillos/         ASP.NET Core server. Saves journeys, and streams a Concept as one JSON event per line.
  ConceptGenerator    Prompts, and the rules for what reaches the map
  Citations           Keeps only citations of passages the server handed out, even as the text streams
  CitationCheck       Asks the model for the quote in a passage that supports each citation, and checks it is there
  JourneyHistory      When everything came to the map, for a replay
  ConceptSearch       Keyword search across journeys, by name, other names, summary and text, with SQLite FTS5
  JourneyExport       A whole journey as one readable JSON file
  JourneyImport       Reads an exported journey, checking everything in it, into a new journey
  ExampleJourney      The journey that explains Lapillos, made from docs/example, for anyone to open a copy of
  ConceptVersions     The versions of a Concept's text, kept when it is written afresh
  DatabaseVersion     The version stamped on the database and journey files, and what to do with a database of another
  People              People, invites and sessions, and the tokens in links and cookies
  SignIn              Who each request is, in each sign-in mode, the setup link, and the sign-in api
  Readers             The rules for a reader's name
  LapillosApp         The whole server, built from configuration, so that tests can run it
  WritingLimit        How much the model may be asked to write, at once and in an hour, by everyone and by each Person
  DailyCap            What writing may cost in a day, for everyone and for each Person, if it is set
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
  DatabaseBackup      The copy of the database every backup begins with, and the backup an admin downloads
  DatabaseRestore     Putting a backup back from the app, which starts the server again in its own process
  BackgroundWork      Writing that goes on without its reader, and is stopped before the server starts again
  OffsiteBackup       Copies of the database and Asset files, kept in S3-compatible storage such as R2
  MapAssets           What a Map Asset is, and Google Maps' links: the one that opens it, and reading a pasted one
  AssetFiles          Which files the database's Assets need, and the check for missing ones when the server starts
  StorageBucket       Just enough of S3's API for those copies, signed with Signature Version 4
src/Lapillos.AppHost/ Aspire's AppHost: runs the server and the web app together on this machine, with a dashboard
src/web/              React and React Flow
  src/ai.ts           Client for the endpoints
  src/citations.ts    Citations in the text, what they cite, and the line saying what was used
  src/Sources.tsx     The note a citation opens, and the list of Sources
  src/AppPage.tsx     The app's own pages, such as Costs and People, with the list of them at the side
  src/Models.tsx      The AI models page: which provider writes, switching, and checking again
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

Databases are kept from version 28, the version first deployed
([ADR 0021](adr/0021-a-step-up-for-every-version-from-28.md)). The migration that made it,
`20261216012159_CreateJourneys`, is never replaced or changed again.

To change what is stored, add a migration of its own for the new version:

```powershell
dotnet tool restore
dotnet ef migrations add Version32 --project src/Lapillos -- --LanguageModel Scripted
```

Then, for version 32 (31 was `Version31` and `Upgrade30To31`):

1. Raise `DataVersion.Current`.
2. Add the step from the version before, as `src/Lapillos/Upgrades/Upgrade31To32.cs`, a `DatabaseStep` whose `From` is
   31, and list it in `DatabaseUpgrades.BuiltIn`. Its `RunAsync` runs the migration's SQL with
   `MigrateAsync(connection, transaction, "Version32", ct)`, and moves or fills data with plain SQL around it. It never
   uses `LapillosDb`, which is the newest model, not the one of its versions. It runs in a transaction with foreign
   keys off, and fails if it leaves a row pointing at one that isn't there.
3. Add the new version to `Layouts` in `DatabaseVersionTests` with the hash the test gives.
4. Run the tests: one writes `tests/Lapillos.Tests/Databases/v32.sql`, the database of the version before upgraded,
   and fails once, asking you to look at it. Add rows for what is new, so that the next upgrade carries them.

When a journey file changes, regenerate the schema for editors and Agents with this PowerShell command.

```powershell
$env:LAPILLOS_WRITE_SCHEMA = '1'
try { dotnet test --filter FullyQualifiedName~JourneySchemaTests }
finally { Remove-Item Env:LAPILLOS_WRITE_SCHEMA }
```

The tests fail until all four are done: one checks that each version from 28 has a step, and one upgrades each kept
test database and checks that its tables match a new database's and that its rows came through. A change to the
journey file's shape raises the version too, and `JourneyImport` has to read files of the versions before. The
end-to-end test of exporting checks the file's version, so raise it in `src/web/e2e/journeys.spec.ts` too.

From version 30, name each migration for the version it makes, `Version<n>`, as the server checks a database's migrations by their
versions ([Database versions](database-versions.md#another-builds-migrations)), and a test fails on any other name. The
number is set when the branch merges: if another branch takes it first, delete your migration and add it again on top
of `main`'s, with the next number, rather than renaming it.

`--LanguageModel Scripted` lets the server be built without a provider's key.

The search table is not part of EF Core's model, so a generated migration knows nothing of it. A change to what is
searched writes the `ConceptSearch` statements in the migration by hand, as `CreateJourneys` does, and the step fills
the table again if it has to. The search tests fail if it is missing.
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

To run them in four parts side by side, in less than half the time:

```powershell
npm --prefix src/web run e2e:parts
```

Each part has its own servers, databases and ports, from 10 to 40 above the usual ones, so the app may stay open at its
own. It builds the server first, which Windows refuses while the server runs from the same checkout. Options for
Playwright go after `--`. Its databases go in `src/web/node_modules/.e2e-parts`, emptied at each start, as eight servers
saving to a busy system disk can stand still for long enough to fail tests. A part's own tests still run one at a time, and a file's tests stay together, in order.

The test of the content security policy runs against the built web app, which the server on port 5180 serves. Run
`npm --prefix src/web run build` first, or that test is skipped.

GitHub Actions runs every check, these included, on each pull request, each push to `main`, and by hand from the Checks
workflow's "Run workflow" button (`workflow_dispatch`), for a branch with no pull request. Its jobs run in parallel:

- `server`, in two parts by the first letter of the test class: the second runs whatever the first leaves out;
- `server-format`, the server's formatting and analyzers;
- `web`, the web app's audit, unit tests, build, lint and formatting;
- `browser`, the end-to-end tests in four parts, which Playwright divides by file. Each builds its own server and runs
  its tests with one worker, because they share a database, and keeps its report and screenshots as an artifact named
  `playwright-<part>`;
- `image`, the deployable image.

The required `checks` job passes only when every part of the first four passes. Branch protection requires `image`
separately.

### Checking the writing by hand

The tests can't tell whether a real model writes well. Before offering a new provider, model or Source, explore about
20 Concepts with it, ambiguous and obscure names among them, and check by hand that:

- text starts within about 3.5 seconds, and a Source answers within its 3 seconds;
- the Related Topics read as well as with the provider used before;
- citations keep the `[n]` form, and at least 9 in 10 of them support their sentence;
- with [citations checked](using-the-app.md#checking-citations), the ones that go are ones a reader would take out, and the
  log's `misquoted` count stays near none.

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

## The example journey

Lapillos comes with a journey about itself, which **Try the example journey** opens a copy of
([Using the app](using-the-app.md#the-example-journey)). It covers everything the app does, and is updated with each
release. Its text is in `docs/example`, one Markdown file for each explored Concept, read in the order of their names. The
build puts them in the server, with the screenshots in `docs/screenshots`, so a change to either takes a new build.
`src/Lapillos/ExampleJourney.cs` makes a journey file of them, which is imported as any other is.

A file starts with what it is, one `key: value` to a line between two lines of `---`:

| Key | What it is |
| --- | --- |
| `name` | The Concept's name, at most 60 characters |
| `parent` | The name of the Concept it grows from, whose file comes before it. The first file, where the journey starts, has none |
| `why` | Why it is worth following, at most 80 characters |
| `summary` | The line under its name, at most 160 characters |
| `written`, `model` | The day its text was last written, such as `2026-12-27`, and the model that wrote it. The card shows both, and that Claude Code wrote it |
| `also` | Optional. Other names search finds it by, with commas between, at most five |
| `link` | Any number: `label \| name`, a Cross-link to another file's Concept. Name, label and name read as a sentence |
| `picture` | Any number: `file \| title`, a screenshot in `docs/screenshots`, kept as an Asset of the Concept |
| `page` | Any number: `path \| title`, a document in this repository that questions and Chats there read, up to four |
| `next` | Any number: `name \| why \| paths`, a Related Topic left to explore, and the documents, with commas between, that it is written from |
| `event` | Any number: `date \| name`, a feature that arrived, for [the Timeline](using-the-app.md#the-timeline). The date is the day of the release it first came in, such as `2026-12-30`. One from before the first release has the day it was merged |
| `era` | In the first file, any number, in order: `date \| name`, a stretch of the Timeline by the day it starts. It ends as the next starts, and the last with the newest `event` |
| `goal`, `loose` | In the first file: the journey's goal, and `name \| why`, a Loose topic waiting in the tray |

Then comes its text, in Markdown, without links or images. Pages lead to the documents as they were at the release the server was
built as, or to `main`'s when it wasn't built as one, and are read from GitHub when someone explores or asks there. Where
[reading pages](sources.md#pages-readers-give) is turned off, the AI writes without them, and knows little about Lapillos.

**Before each release**, in a pull request of its own or with the last change:

1. Go through what changed since the last tag. Write a file for each new feature, change those whose feature changed, and set
   their `written` and `model`. Plain words, short, and nothing that the app doesn't do. Give each new feature, but not each
   change to one, an `event` with the day of this release, and correct it if the tag comes on another day.
2. Take the [screenshots](#screenshots) again when what they show has changed.
3. Run its tests, `dotnet test --filter ExampleJourneyTests`: they import it, and check that its links, pictures, documents
   and Diagrams are there. The end-to-end test `e2e/example.spec.ts` draws each Diagram. CI runs them all, so one that is broken can't be merged.
4. Open it in the app, and read what is new.

## Screenshots

The screenshots in the README, in [Using the app](using-the-app.md) and [Costs and limits](costs-and-limits.md), and in
[the example journey](#the-example-journey) are taken by a script, with Playwright, and kept as WebP:

```powershell
npm --prefix src/web run screenshots
```

It shows the sample journeys listed in `src/web/screenshots/samples.mjs`, and writes the pictures to `docs/screenshots`.
The AI writes those journeys, with the provider and key the server is set up with: about 40 Concepts, which cost 40 cents
with `gpt-6.2-sol` in December 2026. They are kept in `src/Lapillos/data/showcase.db`, which git ignores, so later runs reuse
them and cost nothing, and the server upgrades them as it does any database. The script writes them only when asked, and
stops and says so when that file is missing or too old to upgrade:

```powershell
npm --prefix src/web run screenshots -- --build
```

The screenshots are taken from a copy, with the scripted model, so nothing is written then. The copy's dates are moved
so that the newest journey was last added to a minute ago. The copy runs with sign-in on, in Links mode: the script
takes the setup link from the server's log as Robin, who so owns the samples, then invites Bea and Kai and leaves one
invite open, shares Coffee with everyone and turns on its public link. That way People, Share and the public page have
something to show. Magna Carta is given dates for the Timeline, written by hand in `samples.mjs`. The script runs its own server and web app on ports 5190 and 5193, so it doesn't disturb the ones you
have running. It needs Chromium, installed as for the end-to-end tests, or `SCREENSHOTS_BROWSER` set to a browser that is
here already, such as `msedge`. `SCREENSHOTS_API_PORT` moves its server when something else has port 5190.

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
