# Source plugins: one contract for many Sources

Research and design, 13 December 2026. No application code was written. Code findings come from `main` at commit
`fd175f8`, which includes cost tracking, Concept refresh, the hosting leftovers and Zotero ranking. Facts about other
services come from the linked pages, read on 13 December 2026. Anything marked **Estimate** or **Judgement** is mine.
Items marked **Sean decides** are open.

## Verdict

**Viable. Make the plugin system a .NET interface inside the server, and let MCP be one way to implement it, not the
plugin system itself.**

- Every Source, Wikipedia and Zotero included, implements one interface, `ISource`. It finds Passages for a Concept,
  and it can describe how its Passages, links and media should be shown, as data the web app already knows how to
  draw. No plugin ever sends the browser code.
- One built-in implementation, `McpSource`, talks to an MCP server and maps one of its tools onto `ISource`. That gets
  the Kentico documentation through Kentico's own official MCP server with almost no Kentico-specific code.
- Sources are compiled into Lapillos. No assemblies are loaded at runtime, and no MCP server is started as a process
  inside the container, until a real need appears.

**First slice:** move Wikipedia and Zotero onto `ISource` without changing what the reader sees, then add **the
Kentico documentation** as the first new Source, through `https://docs.kentico.com/mcp`. It needs no credentials,
holds no personal data, works on Fly and at home, and matches your plan to try Lapillos for learning Xperience by
Kentico.

| Order | Source | Role | Mechanism | Hosting | Effort |
|---|---|---|---|---|---|
| 0 | Wikipedia and Zotero on `ISource` | Complements | In-process | Both | Medium: schema and export change |
| 1 | **Kentico docs and API reference** | Complements | Remote MCP | Both | Small to medium |
| 2 | A local codebase (yours, or Kentico's open source repos cloned) | Both, mainly explored | In-process, read-only folder | Home only | Medium |
| 3 | Your Plex library | Both, mainly explored | In-process, Plex's API | Home only | Medium, plus a media proxy |
| 4 | Someone's Google Photos | Explored, picked photos only | In-process, Picker API | Both, with caveats | Large, and limited by Google |

**Why not MCP for everything.** MCP gives one transport, but not one meaning. Every server's search tool returns
different text, so each still needs a mapping onto Passages, and the server must still check every result. Running
local MCP servers also means putting Node or Python into the runtime image, which today is `aspnet` only, and pinning
those packages under the project's package rules. The interface keeps the contract in our hands, and MCP stays
available where a publisher offers an official server, as Kentico does. See [the comparison](#plugin-mechanisms).

## How Sources work today

### The flow

`ConceptGenerator` reads Wikipedia and Zotero at the same time, each only if the journey uses it, under one shared
3-second wait (`WikipediaWait`). Each returns a finding: Passages and, on failure, a `SourceUse` saying why
(unreachable, too slow, limited). It numbers all Passages in one set, Wikipedia's first, builds the prompt, and
streams the text through `CitationFilter`, which keeps only numbers it handed out. It then records, per Source, what
that Source gave the Section.

### What is already a usable contract

These parts are general already, and should stay as they are:

- **The finding shape.** "Find Passages about this Concept, for this question, within a deadline, and never throw:
  report failures as a `SourceUse`." Both `IWikipedia.FindAsync` and `IZotero.FindAsync` have it.
- **`SourceUse`.** Off, Cited, NothingSuitable, Unreachable, TooSlow, Limited fits any Source.
- **Citations.** `CitationFilter` and the one numbering per Section don't care where a Passage came from.
- **Fixed addresses.** Each client builds its own URLs from IDs on named hosts, refuses redirects, and limits its own
  concurrency (Wikipedia one at a time, Zotero four). This is the SSRF defence in [sources.md](sources.md#defences-most-valuable-first).
- **`MediaHosts` and the CSP.** Each Source declares the hosts its media comes from, the content security policy
  allows images from those hosts only, and an Asset is kept only if its address is on its own Source's host.
- **Prompt fencing.** Passages go into a `<passages>` block, marked as untrusted material, with tags inside them
  defused.
- **Import checks.** `JourneyImport` rebuilds links from IDs, never from the file, and applies `MapLimits`.
- **Off by default, server-gated.** The start page offers only Sources the server has settings for
  (`GET /api/sources`), and a journey keeps the choice it started with.

### What is specific to Wikipedia or Zotero

Every one of these has to change for a third Source:

| Where | What is hard-coded |
|---|---|
| `KnowledgeJourney.cs` | `enum Source { Wikipedia, Zotero }`; `UseWikipedia` and `UseZotero` on the journey; `Section.Wikipedia` and `Section.Zotero` columns |
| `Passage` | Zotero-only fields: `ItemKey`, `CitationKey`, `Reference`. `RevisionId` means a Wikipedia revision or a Zotero version |
| `Asset` | Wikipedia's shape: `Article`, `FileName`. Import checks it against Wikipedia's hosts only |
| `ConceptGenerator` | Two fields, two findings, Wikipedia numbered first, the prompt's description of each Source, the image lookup |
| `MediaHosts` | A `switch` on the enum |
| `Sources.cs` | `AvailableSources(bool Zotero)`, and settings read per Source |
| Requests and views | `StartRequest`, `JourneyView`, `ConceptRequest` carry `UseWikipedia` and `UseZotero` |
| Export (v7) and import | `UseWikipedia`, `UseZotero` and per-Source `SourceUse` fields; Wikipedia's links and licence built in `PassagePart` |
| Web app | `ai.ts`, `App.tsx` (two checkboxes), `Sources.tsx` and `citations.ts` branch on `isFromZotero` |

### What the merged work adds

- **Concept refresh** writes a Concept afresh "with the model and Sources of now". With plugins, a Source that has
  been switched off since simply records Off or Unreachable in the new Version, and earlier Versions keep their
  Passages. Nothing more is needed.
- **Cost tracking** records tokens per Model Call. More Sources mean more input tokens, which it will show. Today each
  Source may send up to 12,000 characters (`MaxCharacters` in both clients), so two Sources can already send 24,000.
  With four or five, the contract needs **one budget per Section**, shared between Sources. **Estimate:** 12,000
  characters is about 3,000 tokens.
- **Off-site backups** copy the whole database to R2. Passages are stored in the database, so text cited from a
  private Source (your code, your Plex library) ends up in those backups too. See [Privacy](#privacy).
- **Reader identity** (`IReaderIdentity`) is the seam a future per-person Source would hang on. Today every
  credential belongs to the server, not to a reader.

## The four Sources

### Kentico documentation, guides and open source projects

**What it offers.** Kentico runs an [official MCP server for its
documentation](https://docs.kentico.com/documentation/developers-and-admins/installation/mcp-server) at
`https://docs.kentico.com/mcp`, over Streamable HTTP. It has four tools: `kentico_docs_search` (hybrid vector,
semantic and text search, taking a `question`), `kentico_docs_fetch` (a docs page as Markdown, only for URLs on
docs.kentico.com), `kentico_api_search` and `kentico_api_member` (the .NET API reference). It "requires no
credentials, receives no project data", and allows up to 20 requests a second from one IP address.

**Guides.** The guides live under [docs.kentico.com/guides](https://docs.kentico.com/guides). Whether
`kentico_docs_search` covers them as well as the documentation is not stated. **Not verified.**

**Open source.** The [Kentico GitHub organisation](https://github.com/kentico) lists 104 repositories, including the
training guides, the Community Portal, the migration tools and many MIT-licensed integrations (Lucene search,
component registry, Zapier and others). These are code, so they fit the codebase Source below. GitHub's code search
API [allows 10 requests a minute and covers only the default branch](https://docs.github.com/en/rest/search/search),
which is too slow for every Concept. **Judgement:** clone the chosen repositories into a folder and read them as a
local codebase.

**How to reach it.** Through `McpSource`: call `kentico_docs_search` with the Concept and question, read the results
as Passages, and accept a link only if it is on `docs.kentico.com`. Add `kentico_api_search` when the Concept looks
like an API name. The shape of the search results is not documented on that page. **Not verified:** what fields a
result has, whether it includes the page URL and section, and how long a call takes.

**Privacy.** Public text. Only the Concept names and questions go to Kentico's server.

**Licence.** I found no statement of the documentation's licence. **Judgement:** treat it as Zotero's text is
treated today, quoted for your own reading with a link to the page, until Kentico says otherwise. **Sean decides**,
and you may know whom to ask.

**Hosting.** Fly and home.

### A local codebase

**What it offers.** Files, folders, READMEs, and with Git, history. Passages are excerpts with a path and line range,
shown as code.

**How to reach it.** Two options:

1. **In-process, read-only.** The server reads one or more folders named in settings (`Codebase:Roots`), mounted
   read-only in Docker. It searches file names and contents by the Concept's words, ranks matches as Zotero ranking
   does, and skips anything ignored by `.gitignore` plus a fixed deny list (`.env`, keys, `*.pfx`, `secrets.json`,
   `node_modules`, build output). Every path is resolved, links included, and refused if it lands outside a root.
2. **The reference [filesystem MCP server](https://cdn.jsdelivr.net/npm/@modelcontextprotocol/server-filesystem@2.3.0/README.md)**
   over stdio. It has a `--read-only` mode, takes its allowed folders on the command line, and refuses links that
   point outside them. But it needs Node in the runtime image, runs as a second process, and still returns text that
   Lapillos must map onto Passages. It has no relevance ranking: `search_files` matches names.

**Judgement:** option 1. It is a few hundred lines, no new dependency, and Lapillos keeps control of what is sent to
the model. The deny list is the part to get right, and should be tested.

**Privacy.** High. Code is sent to the AI provider, as Zotero's full text is. Off by default, with a clear note on the
start page. Secrets must never be read, which the deny list and `.gitignore` handle, and the reader can add patterns.

**Hosting.** Home only. On Fly there is no local code. A GitHub-backed variant could work there, but GitHub's search
limits make it a different Source.

### Your Plex library

**What it offers.** Plex [published official API documentation for Plex Media Server in September
2025](https://www.plex.tv/blog/plex-pro-week-25-api-unlocked), at [developer.plex.tv](https://developer.plex.tv/pms/).
It covers library sections (`/library/sections`), items (`/library/metadata/{ratingKey}` and their children), and
search (`GET /hubs/search`, per [this index of the spec](https://apis.io/apis/plex/plex-search-api/)). Items have
titles, summaries, years, genres, cast and collections, and posters and art at paths such as
`/library/metadata/1049/thumb/1434341184`.

**Auth.** Most endpoints need a token in the `X-Plex-Token` header. Plex is moving apps to JWT-based tokens that
expire after 7 days and are refreshed with a key the app registers. A long-lived token from your own account still
works for a personal server. The blog post's sidebar says the Pro Week feature "requires a Plex Pass". **Not
verified** whether that means the API itself needs one.

**Rate limits.** The post mentions built-in protection against abuse but gives no figures.

**Existing MCP servers.** Several community ones, such as [vyb1ng/plex-mcp](https://github.com/vyb1ng/plex-mcp)
(Node, 5 stars), which also has write tools for playlists. None is from Plex. **Judgement:** not worth a second
process and someone else's write tools for a few read calls.

**Media.** Posters are on your Plex server and need the token. The browser can't load them directly without the
token in the page, and the CSP allows only declared public hosts. So Plex needs a **media proxy**:
`GET /api/media/{source}/{key}`, served by Lapillos, which fetches the image with the token, checks its type and size,
and returns it from `'self'`. That keeps the CSP unchanged.

**Privacy.** Medium. What you own is personal; what you watched is more so. **Judgement:** read titles, summaries and
metadata only, never watch history, and say so on the start page.

**Hosting.** Home only. The Plex server is on your network at `http://<host>:32400`. Reaching it from Fly would mean
exposing it or using Plex's relay, which Plex says to use only as a last resort.

### Someone's Google Photos library

**What it offers, now.** Much less than before. Since [31 March
2025](https://developers.googleblog.com/google-photos-picker-api-launch-and-library-api-updates/), the Library API
"will no longer allow access to the elements in a user's library that were not uploaded by your app". Search moved to
the **Picker API**: the person picks photos in Google Photos, and the app may then read only those.

- A picking session sends the person to a `pickerUri`, which [can't be loaded in an
  iframe](https://developers.google.com/photos/picker/reference/rest/v1/sessions). The app polls the session until
  items are picked, up to 2,000 per session.
- Picked items' `baseUrl`s [need an OAuth bearer token on every request and last 60
  minutes](https://developers.google.com/photos/picker/guides/media-items). The scope is
  `photospicker.mediaitems.readonly`.
- Any app using the Google Photos APIs [must pass Google's OAuth verification
  review](https://developers.google.com/photos/overview/authorization). Until then, a project in Testing [is limited
  to 100 named test users, and their sign-ins expire after seven
  days](https://support.google.com/cloud/answer/15549945?hl=en).

**What that means here.** Lapillos can't search someone's library for a Concept. It can only explore a set of photos
the person picked: an album, a trip. Photo metadata is thin (time, size, camera, file name, description if any), so
the text would have to come from the pictures themselves, which means sending photos to the AI provider. Images can't
be hot-linked, so they need the media proxy, and the 60-minute limit means Lapillos would either keep copies, which
breaks the rule that it stores only addresses, or ask the person to pick again.

**Alternative.** Google Takeout exports the library as files with JSON sidecars. At
home, that folder could be read like a codebase: by date, place and album. **Not verified:** the sidecar format today.

**Privacy.** The highest of the four: faces, places, other people. Never on Fly without Access, and never by default.

**Hosting.** The Picker works from either, since it is OAuth. The Takeout route is home only.

**Judgement:** last. Worth it only if "explore a trip's photos" proves to be something you want.

## The two roles

### Complementing a Concept

This is today's model, and the contract below is built on it. Before each Section, every Source the journey uses is
asked for Passages about the Concept and the question, under one deadline. They are numbered in the journey's order of
Sources, given to the model, and cited. Kentico docs fit this exactly. Plex and a codebase can too: "film noir" could
cite the films you own, and "dependency injection" could cite how your own code does it.

### Exploring a Source directly

Here the journey starts from the Source: "my Plex library", "this codebase", "the Xperience docs". Three things are
new:

1. **Browse.** A Source that can be explored lists its top level and the children of any item: Plex sections, genres
   and collections; a codebase's folders; the docs' table of contents.
2. **Anchors.** A Concept can carry an anchor, `(sourceId, itemKey)`. A journey started from an item, or a Related
   Topic picked from the Source's own children, is anchored. When an anchored Concept is written, its Source is asked
   for that item exactly, not searched by name, so "Program.cs" means that file. Other Sources still complement it.
3. **Suggestions from structure.** For an anchored Concept, the Source gives its neighbours (children, siblings,
   linked items), and the model chooses Related Topics from that list as well as its own ideas. Topics taken from the
   list carry their anchor. **Judgement:** add no new Origin; they are still Suggested, with an anchor.

**Judgement:** anchors are the one schema change that the explore role needs. Without them, a journey "about" a
codebase drifts into general knowledge after one step.

This also fits your future side-chat idea: a side chat that starts a new journey could start it anchored to an item.

## The shared contract

### The interface

**Estimate of the shape**, to be settled in code:

```csharp
public interface ISource
{
    SourceManifest Manifest { get; }

    /// Passages about a Concept. Never throws for the Source's own failures.
    Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct);
}

/// Only for Sources whose manifest says Explorable.
public interface IExplorableSource : ISource
{
    Task<IReadOnlyList<SourceItem>> BrowseAsync(string? parentKey, CancellationToken ct);
    Task<SourceItem?> ItemAsync(string itemKey, CancellationToken ct);
}

/// Only for Sources whose media can't be loaded straight from a public host.
public interface IProxiedMediaSource : ISource
{
    Task<SourceMedia?> MediaAsync(string mediaKey, CancellationToken ct);
}

public record SourceQuery(string Concept, string? Start, string? Question, string? AnchorKey, int MaxCharacters);
public record SourceFinding(IReadOnlyList<Passage> Passages, IReadOnlyList<Asset> Media, SourceUse? Failure = null);
```

`ConceptGenerator` then loops over the journey's Sources instead of naming two. Each test Source follows the existing
`ScriptedZotero` pattern.

### The manifest

Each Source describes itself once, and `GET /api/sources` returns every enabled Source's manifest, minus secrets:

| Field | Example | Used for |
|---|---|---|
| `Id` | `kentico-docs` | Stored in the database and exports, instead of the enum |
| `Name` | Kentico documentation | Start page, Sources list |
| `ModelDescription` | "Kentico's official documentation for Xperience by Kentico" | The prompt's "the passages come from" line |
| `Roles` | Complements, Explorable | Which parts of the UI offer it |
| `Presentations` | Prose, Code, Record, Image | Which renderers its Passages use |
| `LinkHosts` | `docs.kentico.com` | Links are kept only on these hosts, as media is today |
| `MediaHosts` | `upload.wikimedia.org` | The CSP, as today. Empty for proxied media |
| `Data` | see [Privacy](#privacy) | Start page note, hosting checks, export |
| `Credit` | "Text from Wikipedia, CC BY-SA 4.0." | The line under the Sources list |
| `Wait`, `Concurrency` | 3 s, 4 | Per-Source limits, instead of one shared wait |

### Passages

`Passage` becomes general. The Zotero-only fields become fields any Source may fill:

| Today | Becomes | Wikipedia | Zotero | Kentico docs | Codebase | Plex |
|---|---|---|---|---|---|---|
| `Source` (enum) | `SourceId` (string) | `wikipedia` | `zotero` | `kentico-docs` | `codebase` | `plex` |
| `Title` | `Title` | Article | Reference title | Page title | File path | Film or show |
| `Heading` | `Heading` | Section | Abstract, Full text, Web page | Page section | Symbol or lines | Summary |
| `RevisionId` | `Locator` (string) | Revision ID | Item version | Page date, if given | Commit and line range | Rating key |
| `ItemKey` | `ItemKey` | Article title | Item key | Page path | Path | Rating key |
| `Reference` | `Byline` | none | "Smith and Jones, 2024" | none | none | "1974, Roman Polanski" |
| `CitationKey` | `Handle` | none | `smith2024concrete` | none | `src/Program.cs:12-40` | none |
| none | `Presentation` | Prose | Prose | Prose | Code (language) | Record |
| none | `Link` | Built from title and revision | none | Page URL on docs.kentico.com | none | none |

Links stay server-built: a Source builds them from IDs, and the server drops any link not on the Source's
`LinkHosts`. Import still rebuilds or re-checks every link and never trusts the file.

### UI as data

A Source never ships a script, a stylesheet or an iframe. It says what kind of thing each Passage and each media item
is, and the web app draws the kinds it knows:

| Presentation | Drawn as | First user |
|---|---|---|
| Prose | Today's passage text | Wikipedia, Zotero, Kentico docs |
| Code | A code block with the language, path and line numbers, highlighted in the browser | Codebase |
| Record | A short list of label and value pairs, from a fixed set of up to 8 | Plex |
| Image | Today's Asset card: picture, credit, licence, link | Wikipedia, Plex through the proxy |

An unknown kind falls back to plain text. Each Source also gets a name and a fixed icon from the app's own set in the
Sources list, instead of `isFromZotero` branches.

**MCP Apps are out.** MCP's [first official extension, MCP Apps](https://blog.modelcontextprotocol.io/posts/2026-01-26-mcp-apps/),
lets a server ship HTML and JavaScript that the host renders in a sandboxed iframe. That is exactly the
plugin-supplied script this design rules out, and Lapillos's CSP sets `frame-ancestors 'none'` and allows no frames.
`McpSource` ignores any UI a server offers.

### Settings and credentials

Each Source reads its own configuration section, as Zotero does: `Sources:KenticoDocs`, `Sources:Codebase:Roots`,
`Sources:Plex:Url` and `Sources:Plex:Token`. Each validates at start and throws `SettingsException` when half set, so
the server won't start in a broken state. Keys stay on the server, never reach the browser or the model, and are
named in `.env.example`.

A Source is offered only when its settings are complete, as Zotero is today.

### Privacy

Each manifest's `Data` block says:

| Flag | Values | Effect |
|---|---|---|
| `Kind` | Public, Personal | Personal Sources are off by default and show a note on the start page |
| `ToModel` | Text, Metadata only, Never | What reaches the AI provider. Zotero's `FullText` setting becomes this |
| `Hosting` | Anywhere, Home only | A Home-only Source refuses to start in Production with Cloudflare Access off |
| `InExport` | Passages, Titles only | What an export keeps. See below |

**Export and backups. Sean decides:** should exports and off-site backups keep the text of Passages from Personal
Sources? Today they keep Zotero's abstracts and full-text parts. **Judgement:** keep them in backups (they are your
own copy), and let an export leave Personal Passages out, with a tick-box that is off by default, since exports are
for sharing.

With Access on, Fly serves only the emails you allow, so a Personal Source there is a choice, not a leak. Hosting rules
only need to stop a Personal Source on a server anyone can reach.

### Storage

- `Journey.UseWikipedia` and `UseZotero` become a list of Source IDs, in the order the reader chose.
- `Section.Wikipedia` and `Section.Zotero` become a small table, `SectionSource(SectionId, SourceId, Use)`.
- `Passage` changes as above. `Asset` gains `SourceId` and loses Wikipedia's names (`Article` becomes `Title`).
- `Concept` gains an optional anchor, `(SourceId, ItemKey)`, for the explore role.
- **Export v8**, with import still reading v5 to v7 by mapping the old fields. A journey that cites a Source this
  server doesn't have keeps its Passages, and goes on without that Source, as Zotero does today.

As journeys are disposable until deployed, the single migration is replaced and the README says to delete the local
database.

## Plugin mechanisms

| | In-process interface | Assemblies loaded at runtime | MCP client | Our own HTTP protocol |
|---|---|---|---|---|
| Who writes a Source | Us, in this repo | Anyone | Anyone who runs an MCP server | Anyone |
| New dependency | None | None | `ModelContextProtocol.Core` | None |
| Control over requests | **Full**: fixed hosts, no redirects, limits | Full but the plugin can do anything | Over the call only; the server fetches what it likes | Over the call only |
| Trust | Our code | **Full trust** in the server process: keys, database | The server is outside our process; its results are untrusted | Same as MCP |
| Result checking | Typed | Typed | **Every result** checked: shape, size, links, hosts | Every result checked |
| Mapping onto Passages | In the Source | In the plugin | **Per server**: tool output varies | Fixed by our protocol |
| Local servers | n/a | n/a | stdio: needs Node or Python in the runtime image | Each is a container |
| Reuses existing work | No | No | **Kentico docs, filesystem, Git, community servers** | No |
| Tests | Scripted fakes, as now | Harder | A fake MCP server, or record and replay | A fake HTTP server |

**In-process interface.** The simplest that meets every requirement you've named. Adding a Source is a pull request
to Lapillos, which for one person's app is fine.

**Assemblies at runtime.** .NET has no sandbox for loaded code, so a plugin would run with the server's keys and
database. It solves a problem Lapillos doesn't have: strangers writing plugins. **Not recommended.**

**MCP.** The [C# SDK](https://www.nuget.org/packages/ModelContextProtocol) is official, at 2.4.1, with a
client-only package, `ModelContextProtocol.Core`. Its [2.0 release](https://devblogs.microsoft.com/dotnet/announcing-v20-of-the-official-mcp-csharp-sdk/)
implements the stateless 2026-07-28 protocol and still talks to older servers. Points that matter here:

- **The model gets no tools.** MCP tools are designed to be [chosen by a model](https://modelcontextprotocol.io/specification/2025-11-25/server/tools.md).
  Lapillos would call them itself, the same way every time, and hand only Passages to the model. That keeps defence 1
  of [sources.md](sources.md#defences-most-valuable-first): the model has nothing to misuse.
- **Allow-list tools by name.** Community servers often have write tools, such as Plex playlists. `McpSource` calls
  only the tools its configuration names.
- **Check every result.** The spec says clients [should validate tool results before passing them to a model, and
  must treat tool annotations as untrusted](https://modelcontextprotocol.io/specification/2025-11-25/server/tools.md).
  `McpSource` applies the passage budget, `MapLimits`-style length checks, and `LinkHosts`, and drops anything else.
- **Remote first.** A remote server over HTTPS, at a fixed address in settings, is like any other fixed host. Local
  servers over stdio need a second runtime in the image and package pinning, so they wait for a concrete need.
- **No MCP Apps, no sampling.** Sampling, which lets a server ask the client's model to write, is
  [deprecated in 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/changelog) anyway.

**Our own HTTP protocol.** Language-neutral and isolated, but it invents what MCP already is, with nobody else
speaking it. **Not recommended.**

**Recommendation:** the in-process interface as the contract, with `McpSource` as one implementation for remote MCP
servers. Kentico's docs server is the concrete reason to take the MCP dependency now.

## First slice

On one branch, two steps, each with its own commits.

**Step 0: one contract, no visible change.**

1. Add `ISource`, `SourceManifest`, `SourceQuery`, `SourceFinding`.
2. Move `WikipediaClient` and `ZoteroClient` behind it, with Wikipedia's image lookup as its media.
3. `ConceptGenerator` loops over the journey's Sources with per-Source waits and one shared passage budget.
4. Schema, views and export v8 as in [Storage](#storage). `MediaHosts` reads manifests.
5. `GET /api/sources` returns manifests. The existing tests pass with the Source IDs swapped in.

**Step 1: Kentico docs over MCP.**

1. Add `ModelContextProtocol.Core`, at an exact version at least 7 days old, per the package rules.
2. `McpSource`: a remote server URL, the tool to call, how to read each result into Passages, `LinkHosts`, and a
   manifest, all from settings. Off unless `Sources:KenticoDocs:Enabled` is true.
3. Map `kentico_docs_search` results to Prose Passages linking to docs.kentico.com.
4. Tests with a fake MCP server in the test project, and a manual check against the real server.
5. **Test before going further:** 20 Xperience Concepts. Continue if the docs answer within 3 seconds and at least 9
   in 10 citations, checked by hand, support their sentence.

**What Claude Code would build on the UI side:**

- The start page lists Sources from `/api/sources`, each with a tick-box, its name and, for Personal Sources, the data
  note. This replaces the two hard-coded checkboxes and their two `localStorage` keys.
- `Sources.tsx` and `citations.ts` draw Passages by `presentation` and show each Source's name and credit from its
  manifest, with no `isFromZotero` branches. Links come only from the Passage's server-built `link`.
- The line under the text, which says what was really used, lists each Source's `SourceUse`.
- Later, with the codebase: the Code renderer, and a "Start from a Source" browser for anchored journeys.

## Risks

- **Prompt size.** Each Source adds text, cost and delay. The shared budget and per-Source waits are needed from the
  first new Source.
- **MCP output drifts.** A remote server can change its result text without notice, and the mapping breaks quietly.
  `McpSource` should log, and record Unreachable, when a result can't be read.
- **Private text in prompts.** Code and libraries go to the AI provider. The data flags and defaults are the defence;
  the reader's choice is the decision.
- **Secrets in a codebase.** The deny list must be right before the codebase Source ships.
- **Google's limits** could make the Photos Source not worth building at all.

## Decisions for you

1. **In-process interface with `McpSource`, or MCP for every Source?** I recommend the first.
2. **Kentico docs first?** I recommend it: public, no credentials, works on Fly, and it serves your Kentico learning
   trial.
3. **May Kentico documentation text be quoted in Passages and kept in journeys?** I found no licence statement.
4. **Explore role: are anchors the right idea**, and should the model choose Related Topics from the Source's own
   structure?
5. **Exports and Personal Sources:** keep their Passages, or leave them out by default?
6. **Plex: titles and summaries only, never watch history?**
7. **Google Photos: the Picker, Takeout, or not at all?**
8. **Kentico's open source repos: cloned and read as a codebase at home, or through GitHub on Fly?** GitHub's code
   search is 10 requests a minute.

## What this asks of storage and hosting

- One schema change, replacing the single migration: Source IDs on journeys, `SectionSource`, general Passage and
  Asset fields, Concept anchors. Export v8.
- No new runtime in the image for the first slice. MCP over HTTPS is a .NET package.
- A media proxy endpoint when Plex arrives, behind the same Access and cross-site checks as the rest of `/api`, with
  its own limit on requests.
- `.env.example`, `docs/sources.md` and the README's hosting pages gain each Source's settings.
- The codebase Source needs a read-only volume in `compose.yaml`.

## Not verified

- The shape of `kentico_docs_search` results, their speed, and whether they cover the guides.
- The licence of Kentico's documentation.
- Whether Plex's API needs a Plex Pass, and its rate limits. How poster URLs behave with a JWT token.
- `ModelContextProtocol.Core` 2.4.1's own dependencies, and whether they fit the package rules.
- Google Takeout's sidecar format today.
- Nothing was compiled or run, and no MCP server, Plex server or Google API was called.
