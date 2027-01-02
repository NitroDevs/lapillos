# Lapillos as an MCP server

Agents such as Claude Code or Cursor can read a Person's journeys, and build new ones, through an MCP server at `/mcp`.
An agent that knows a codebase can map it as a journey while it talks with its user, and the user carries on reading
it in the app. The design is [ADR 0017](adr/0017-one-journey-schema-for-import-and-an-mcp-server.md), and searching the Sources the app
holds is [ADR 0019](adr/0019-agents-search-the-sources-the-app-holds.md). Both are off by default and may change while
they are tried.

## Turning it on

| Setting | What it is |
| --- | --- |
| `Mcp:Enabled` | `true` turns on `/mcp` and the token routes. Off, both answer 404 and the Menu shows no tokens |
| `Mcp:Write` | `true` adds the write tools for write tokens. It does nothing while `Mcp:Enabled` is off |
| `Mcp:Sources` | `true` adds the tools that search the Sources the app holds, for any token. It does nothing while `Mcp:Enabled` is off |
| `Mcp:Asks` | `true` lets a reader leave Explore and what else they ask of a topic to [their own agent](explore-with-your-own-agent.md), and adds the tools it answers with, for write tokens. It does nothing while `Mcp:Write` is off |
| `Mcp:PerToken:PerMinute` | The calls a token makes in a minute, 120 if not set, from 1 to 10,000 |
| `Sources:{id}:Mcp:PerMinute` | The agent searches a minute the whole app makes of one Source, from 1 to 10,000. Zotero has 20 if not set; the others none |

`/api/me` says which are on, as `mcp: { enabled, write, sources, asks }`, so the web app knows what to show.

## Agent tokens

An agent signs in with an agent token that its Person makes for it, and every call is that Person's: it reads and
writes what they may in the app, no more. A token is shown once, when it is made; the server keeps only its hash.

- `GET /api/me/agent-tokens` lists the Person's tokens: `id`, `name`, `access` (`read` or `write`),
  `ownSources`, `createdAt`, `expiresAt` and `lastUsedAt` (null until it is used, then kept to the minute).
- `POST /api/me/agent-tokens` with `{ name, access, days, ownSources }` makes one and answers it with `token`,
  which starts `lapillos_`. `name` is 1 to 100 characters and marks what the agent writes. `days` is 1 to 365, 90 if
  left out. A Person has 10 tokens at most (409 `tokenLimit`). With sign-in links (`SignIn:Mode` `Links`), a token is made only
  within 10 minutes of signing in (403 `signInAgain`), as a passkey is.
- `DELETE /api/me/agent-tokens/{id}` revokes one.
- An admin revokes all of a Person's tokens with `DELETE /api/admin/people/{id}/agent-tokens`, and People shows each
  Person's count as `agentTokens`. Removing a Person removes their tokens.

An agent reads all of every journey its Person may open, as they do in the app. Only the owner's agent exports one.

`ownSources` lets the agent search the Person's own Sources too, such as Zotero or Plex, where the Person may use them and
`Mcp:Sources` is on. Agent tokens in the Menu offers it as "Search my own Sources", and only then.

Version 48 ended the tokens that were promised less: those made without personal text, and those of readers. Make a new
one for an agent that is refused with 401.

## Connecting an agent

`/mcp` speaks MCP's Streamable HTTP, stateless, with the token as a bearer token. For Claude Code:

```sh
claude mcp add --transport http lapillos https://lapillos.example.com/mcp \
  --header "Authorization: Bearer lapillos_..."
```

### From this repository

Claude Code, opened in this repository, finds the server in `.mcp.json` at `http://localhost:5180/mcp`, the server
Aspire runs. Under Aspire, `Mcp:Enabled` and `Mcp:Write` are on, unless `Mcp__Enabled` or `Mcp__Write` is set to
`false` before `aspire start`.

1. Start the app with `aspire start`, open http://localhost:5183, and make a write token in the Menu.
2. Put it in `.env` at the repository's root, which git ignores, as `LAPILLOS_MCP_TOKEN=lapillos_...`.
   `.env.example` has the line.
3. Open `claude` in the repository and approve the `lapillos` server the first time it asks.

`.mcp.json` doesn't hold the token: its `headersHelper` runs `node scripts/mcp-headers.mjs`. That script reads the token
from `.env` and gives Claude Code the `Authorization` header each time Claude Code connects. Claude Code doesn't read
`.env` itself, and it keeps variables whose names look like secrets away from a helper, so the token lives in the file.
A token belongs to the database it was made in: make another after switching `Database:Path`, such as to
`data/agent.db` for testing.

#### A first journey

With the server connected, ask the agent for a journey about this repository, for example:

```text
Build a Lapillos journey for me with the lapillos MCP server.

Journey topic: the Lapillos repository.
Focus: the project's overall architecture, mostly on the API side: its key types, services, and design and architectural patterns.

Read the code before you write about it, and cite the files each topic is drawn from. Where two topics depend on each other across branches, join them with a cross-link.

Keep the journey to 50 topics at most, and branch in whichever directions will best help someone understand the repository.

If you aren't sure how best to model these concepts as a journey and its topics, ask me before you start.
```

The agent reads the code, then builds the journey with `start_journey`, `add_concept`, `add_section` and
`add_cross_link`. It appears in the app's Library, where you carry on reading it.

Before the MCP server reads a request, `/mcp` refuses:

| Answer | Code | When |
| --- | --- | --- |
| 404 | | `Mcp:Enabled` is off |
| 409 | `databaseVersionUnsupported` | The database waits for someone to choose what to do with it, as in [Database versions](database-versions.md) |
| 403 | `httpsNeeded` | The request isn't over https, unless `SignIn:AllowHttp` is on or the app is at a local address |
| 403 | `originRefused` | It has an `Origin` other than the app's own, so a web page can't call it with a token it found |
| 401 | `tokenInvalid` | No token, or one that is unknown, revoked, out of date or of a removed Person. With `WWW-Authenticate: Bearer` |
| 429 | `tokenLimit` | The token has made `Mcp:PerToken:PerMinute` calls in the last minute. With `Retry-After: 60` |
| 429 | `largeCallLimit` | The request is longer than 256 KB, or calls `export_journey` or `import_journey` at any length, and has waited 30 seconds for its turn, as [below](#calls-with-whole-files). With `Retry-After: 10` |

Answers come as one-event server-sent event streams, as the MCP SDK writes them, not as plain JSON.

### Calls with whole files

A call that sends a file holds it in memory several times over, as bytes, base64 and JSON, and so does one with a whole
journey. So that a few at once don't use up a small server's memory, two are under way at a time, for all tokens
together: requests longer than 256 KB, and `export_journey` and `import_journey` whatever their length. Up to 16 others
wait their turn, for up to 30 seconds, and the rest are refused with 429 `largeCallLimit`: the request itself, or for
those tools the call, with `retryAfter` 10. A call that has its turn is ended when it sends, or reads its answer, at less
than 32 KB a second. An agent does best to send files one at a time. `get_asset` needs no turn, as the server reads its
file piece by piece while it sends it.

## Tools

A tool that refuses answers an error result whose text is JSON: `{ status, code, message, problems }`, with the status
the api would give, such as 404 `notFound` for a journey the Person can't read, 403 for one shared to read, 423
`locked` under someone else's lock and 409 `conceptBusy` while a Concept is written. `problems` lists every problem a
check found, each with a JSON path and a message.

Reading, with any token:

| Tool | Arguments | What it gives |
| --- | --- | --- |
| `list_journeys` | `whose` (`mine` or `shared`), `subject`, `archived`, `skip`, `take` | The Library, latest first. `listed` says whether a journey is on the [Public list](sign-in-and-sharing.md#the-public-list) |
| `search` | `query`, `subject` | Concepts across the journeys the Person may read. A `query` longer than 500 characters is refused with 400 `queryInvalid` |
| `get_journey` | `journeyId` | The map: Concepts, Connections, Cross-links, Bridges (with `toId` and `why` for one between two Concepts), the lock, and whether it is `public` and `listed`, without text |
| `read_concept` | `journeyId`, `conceptId`, `version`, `sectionIds` | A Concept's text, current or an earlier Version, with Section ids and writers. With `sectionIds` only those Sections |
| `reading_now` | `journeyId`, `since` | Where the Person reads: their place and their Visits since a time, the last day by default |
| `export_journey` | `journeyId`, `forRepository`, `withFiles` | The whole journey as a file, for its owner (403 `ownerOnly` for anyone else), with its Assets as [below](#assets-in-an-agents-export). `withFiles` puts each image's and PDF's bytes inside. `forRepository` gives the file to commit as `name.lapillos.json`. A file larger than an import takes (20 MB) is refused with `413` `exportTooLarge`, never cut short |
| `get_schema` | | The journey JSON Schema, also at [journey.schema.json](journey.schema.json) |
| `list_assets` | `journeyId`, `conceptId` | The journey's [Assets](using-the-app.md#assets), each with the Concepts it supports, or only those that support one Concept |
| `get_asset` | `journeyId`, `assetId` | One Asset as JSON, then its file: an image as an image content block, a PDF as an embedded resource whose blob is the file in base64, `mimeType` `application/pdf`. A Diagram Asset is its Mermaid `text`, and a [Map Asset](using-the-app.md#map-assets) its `map`, with `mapUrl` to open it, in the JSON, with nothing after it |
| `search_document` | `journeyId`, `assetId`, `query`, `maxCharacters` | Passages from a [PDF the journey keeps](using-the-app.md#citing-a-pdf): its start and the parts closest to the query, each with its page and a `ref` to cite it by, as for `search_sources` [below](#tools). `pages` and `pagesRead` say how much of it was searched. One with no text, such as a scan, is refused with 422 `documentNoText`, one that can't be read with 422 `documentUnreadable`, and while others are being read with 503 `documentBusy` |
| `list_diagrams` | `journeyId`, `conceptId`, `skip` | The Inline Diagrams in a Concept's current text: each completed Mermaid fence's `sectionId`, `at`, `supported`, `kind` (when supported) and `text`, and `assetId` once kept |
| `get_timeline` | `journeyId` | What the journey [dates](#dating-a-journey): its Concepts' Events in the order of time, each with where its quote is cited, and its Eras |

Writing, with a write token while `Mcp:Write` is on. A read token doesn't list these, and calling one is refused with
403 `writeRefused`:

| Tool | Arguments | What it does |
| --- | --- | --- |
| `import_journey` | `journey` | Makes a new journey from a whole file, as Import does, reading each file named by reference as [below](#assets-in-an-agents-export) |
| `start_journey` | `name`, `sources`, `goal` | Starts a journey with one unexplored Concept |
| `add_concept` | `journeyId`, `parentId`, `name`, `why`, `anchor`, `askId` | Adds a Concept, marked as an agent's. Refused with 409 `alreadyOnMap`, and the existing id, if the name is on the map |
| `add_section` | `journeyId`, `conceptId`, `section`, `summary`, `askId` | Adds a Section, marked as written by the token's agent. The first Section of a Concept is refused with 409 `alreadyOnMap`, and the other's id, if another Concept of its name is explored. A PDF it cites must be one this journey keeps, or it is refused with 404 `documentNotFound` |
| `add_cross_link` | `journeyId`, `fromId`, `toId`, `label` | Joins two Concepts. Refused with 409 `alreadyJoined` if they are |
| `revise_section` | `journeyId`, `sectionId`, `section` | Writes one of the agent's own Sections again, as a new Version. Highlights stay with the earlier Version. |
| `rewrite_concept` | `journeyId`, `conceptId`, `askId`, `version`, `sections`, `summary` | Writes a Concept's whole text again, whoever wrote it, and only for a Write afresh [Ask](explore-with-your-own-agent.md#write-afresh) |
| `add_bridge` | `journeyId`, `askId`, `hops`, `from` | Builds a whole Bridge at once, and only for a Bridge [Ask](explore-with-your-own-agent.md#building-a-bridge) |
| `rename_journey` | `journeyId`, `name` | Renames the Start for the owner, up to 200 characters. Existing text stays as written. |
| `revise_concept` | `journeyId`, `conceptId`, `name`, `why`, `summary` | Changes a Concept the agent added |
| `add_image` | `journeyId`, `title`, `data`, `conceptIds` | Keeps an image, in base64, as an Asset the agent supplied, linked with the Concepts given. JPEG, PNG, GIF or WebP of at most 5 MB, checked by its bytes. |
| `add_document` | `journeyId`, `title`, `data`, `conceptIds` | Keeps a PDF, in base64, as a [Document Asset](using-the-app.md#document-assets) the agent supplied, linked with the Concepts given. At most 5 MB, checked by its bytes: one damaged is refused with `documentInvalid`, one encrypted with `documentEncrypted`. Lapillos reads its text only when it is searched or a reader's question is asked of it. |
| `add_map` | `journeyId`, `title`, `link` or `place`, `latitude`, `longitude`, `zoom` and `googlePlaceId`, `conceptIds` | Keeps a place, a point or an area as a [Map Asset](using-the-app.md#map-assets) the agent supplied, linked with the Concepts given. From a Google Maps link, or a place, coordinates or both. Refused with `mapInvalid`, `mapLinkInvalid`, `mapLinkShortened` or `mapLinkNotSupported` as [there](using-the-app.md#map-assets). Nothing is asked of Google, so the agent checks that the place is the one meant. |
| `rename_asset` | `journeyId`, `assetId`, `title` | Gives an Asset another title, as [Assets](using-the-app.md#assets) describes, and so every quote from a PDF. Refused with 403 `assetNotYours` for an Asset someone else supplied to another's journey |
| `link_asset` | `journeyId`, `assetId`, `conceptId` | Links an Asset with a Concept of the same journey |
| `unlink_asset` | `journeyId`, `assetId`, `conceptId` | Unlinks it. The Asset stays with the journey |
| `extract_diagrams` | `journeyId`, `diagrams` or `conceptId` | Keeps Inline Diagrams as Diagram Assets, as [Extracting Diagrams](#extracting-diagrams) describes |
| `set_timeline` | `journeyId`, `model`, `concepts`, `eras`, `askId` | Gives Concepts their Events, and the journey its Eras, as [Dating a journey](#dating-a-journey) describes |

`askId` is only for writing what the Person asked for in the app, with `take_ask` and its companions, as in
[Exploring with your own agent](explore-with-your-own-agent.md#the-tools).

When writing a journey, give `add_section` a `summary` alongside `section` on the first call for each Concept,
including the start. Write one sentence for the stone, at most 160 characters without a web address.
The server fills an empty summary from the first Section. Later Sections leave it alone. The argument is optional. Check the summaries with `get_journey` before exporting.
The shorter `why` invites the reader to explore. Where a summary is missing, the stone can show that invitation
or, for the start, the Goal. Neither changes the saved summary.

A Section is `{ text, model, passages, provider }`, and a Passage `{ number, source, title, text, heading, locator, itemKey, byline, handle, presentation, retrievedAt, paraphrased }`, in the shapes of the schema. Its
text is checked as an import's is: at most 20,000 characters, with only the links its Sources may have. A Concept has
500 Sections at most. An agent revises only what an agent wrote for the same Person; the app's own text, and other
People's, it leaves as it is. A journey made by `import_journey` is the Person's, and its Concepts aren't marked as an
agent's.

**Everyone who can open a journey sees all of it,** and anyone with its link does when it is `public`. Nothing in one can
be kept back: a Section, a Passage or an Event given as `"visibility": "personal"`, as agents told of an earlier release
still may, is refused with 400 `journeyInvalid` and why. Leave such a thing out, or keep it in a journey of its own.

Deleting an Asset is the app's.

### Dating a journey

A Concept can have Dated Events, and a journey Eras ([ADR 0037](adr/0037-dates-are-kept-as-written-and-their-evidence-looked-for.md)).
The app shows them on [the Timeline](using-the-app.md#the-timeline). `GET /api/journeys/{id}/timeline` gives what
`get_timeline` does, for anyone who may read the journey.

```json
{
  "journeyId": "0193f6c2-…",
  "model": "claude-opus",
  "concepts": [
    {
      "conceptId": "c14",
      "events": [
        { "name": "First assembly meets", "date": "1619-07-30", "quote": "On July 30, 1619, burgesses met" },
        { "name": "The Starving Time", "date": "1609/1610" }
      ]
    }
  ],
  "eras": [{ "name": "First settlements", "date": "1607/1660" }, { "name": "Royal colonies", "date": "1660/1763", "conceptId": "c3" }]
}
```

- **Dates** are given as the Source has them, in its calendar:

  | Date | Means |
  | --- | --- |
  | `1841-03-04`, `1841-03`, `1841` | A day, a month, a year |
  | `163X`, `17XX` | The 1630s, the 1700s |
  | `1617~`, `1617?` | About 1617, and 1617 but disputed. Either can follow any of those above |
  | `1789/1801`, `1789/..` | From one to the other, and still going on |
  | `-0043`, `0000` | 44 BCE and 1 BCE |

  What lasted, such as a term, a war or a time under one ruler, is one Event from its start to its end when the journey
  gives both, even at different Concepts, and even when it is the Concept itself. When the journey gives only one end,
  that end is dated alone, as `..` is only for what still goes on. A start or an end is an Event as well only when it
  matters by itself, such as a founding or a surrender. The whole life of a person, a place or an institution is not a
  stretch. Ends may be of different kinds, as in `1865?/1877-03`. A date is as exact as the journey is, at that Concept
  or another: one President's page may give the day the next began.

  A double year for one act isn't a stretch. Before 1752, a day or month from January to March with one is a single year in
  two calendars, as the new year came in March in one of them. The later is given: 14 March 1643/44 is `1644-03-14`. An
  English or colonial year alone is taken the same way. Any other may be either year, and the earlier is given as about:
  an act in the winter of 1607/08 is `1607~`, and one in 594/3 BCE is `-0593~`.
- **Each Event is given once**, at the Concept that tells most about it.
- **Lists are whole.** A Concept's `events` replace every Event agents gave it for this Person, for the owner also those
  the app's own model gave it or a file brought, and
  `eras` all of the journey's. An empty list takes them away, and a Concept without `events` is refused. What is left out of the call stays, so a long journey can be
  dated a few Concepts at a time, and the same call made twice changes nothing the second time.
- **For an Ask to find dates, lists only add.** With the `askId` of [one](explore-with-your-own-agent.md#finding-dates), each
  Concept also has `readSectionIds`, the Sections the agent read, and `events` holds only what to add. One given again by its
  name is left out. Without such an Ask, `readSectionIds` is refused.
- **What a Person corrected by hand stays.** Such an Event has `correctedBy`, and no agent. No list replaces it or
  takes it away. Given again as it is, it changes nothing. Given with its name and another date, the call is refused,
  unless the agent gave that one too.
- **All of a call is saved, or none.** It is refused with 400 `journeyInvalid` and every problem's path.
- **A quote** gives the date, or part of it, copied from one Passage the Concept's text cites now, at least 8 letters and at most 300 characters. Case,
  spaces and punctuation needn't match. One that isn't there is refused: correct it, or leave
  it out, and the Event shows as the agent's claim. When the text is written again without those words, `citation` is null, and
  the Event stays, as its writer's claim.
- **On a shared journey** an agent leaves other People's Events as they are, and only the owner's replaces Eras that another
  Person's agent gave (403 `ownerOnly`). What came in an imported file, and what the app's own model gave, is the owner's to
  replace. The app's has a `model` and no `agent`.
- **Limits:** 20 Events a Concept in one call, or as many as it has when merging or a file left more, 500 a journey, and 8 Eras, which may not overlap. One may end on the date the
  next starts on, and there may be gaps between them.

The app corrects one Event with `PUT /api/journeys/{id}/timeline/events/{eventId}` and `{ name, date, quote }`, whole, and removes it with `DELETE`. With `writtenAt` as the Event had it, a correction made since
isn't written over: 409 `eventChanged`. Both are 204, for the owner, or for who may edit the journey and had it given
for them. They are refused with 400 `eventInvalid`, 403 `ownerOnly`,
404 `eventGone` and 409 `eventTwice`, each with a `message`, and 423 `locked`.

### Citing pages on the web

Cite a page the agent read itself with `source` `pages`, the page's https address as `itemKey`, the site as `byline`, and
its `title`. Set `paraphrased` to true when `text` is the agent's own words for what the page says. Leave it out for an
excerpt, word for word. A reader sees which it is, and gets a link to the page.

The server links only to https pages on the public web, with no port, user name or password, and takes off a `#fragment`.
It doesn't open the page, so the address and the words are the agent's claim, as the Section's mark says. A Passage whose
link isn't allowed is kept without it, and the answer's `linksLeftOut` gives its `path` and why, from `add_section`,
`revise_section` and `import_journey`. Correct it with `revise_section`. Sources whose links depend on this server's
settings, such as trusted websites, are reported the same way.

A public link shows every Passage with its title and address. Leave the address out when it is private itself, such as one
with a token in it. An export keeps the address and `paraphrased`, and an import checks
the address again.

### Writing a whole journey

An agent that writes a journey from a Goal does what the app's [plan](using-the-app.md#preview-a-journey-plan) does, in its
own steps:

1. **Plan before writing.** Agree with the Person on the starting Concept, the Goal, how to group and what must be covered.
   Use an established list where there is one, and name it. Agree on limits: total Concepts, with the start and any
   grouping or synthesis Concepts counted, depth from zero at the start, children for each parent, and Cross-links. They
   are ceilings, never targets. If the coverage doesn't fit, offer wider limits or less coverage.
2. **Build the map.** `start_journey` with the `goal`, then `add_concept` with parents before children. 409 `alreadyOnMap`
   gives the id of the Concept that has the name: use it, and add no second one.
3. **Write each Concept**, the start included, with `add_section`: what it is, a concrete example, and how it bears on
   the Goal. Give a `summary` with the first Section, and cite what each claim rests on.
4. **Relate them once both ends are written.** Use `add_cross_link` for what the map doesn't already say, such as a
   cause, a contrast or a dependency, the most useful first. In a sequence, join every step in its direction. Where a
   relationship needs explaining, propose a Concept for it within the limits, with one parent and a Cross-link to the
   other end.
5. **Check the result.** Read `get_journey`: every item covered once, a Section and a summary on every Concept, the limits
   kept, every step of a sequence joined. Then `export_journey`, and check that each Passage has its `link` and
   says whether it is paraphrased. Report what is missing rather than calling the journey complete.

To go on after an interruption, start from `get_journey`: a Concept that is explored is done.

### Assets in an agent's export

`export_journey` carries every Asset of the journey, each with the Concepts it supports. [Who sees, copies, exports
and imports a journey and its Assets](asset-rules.md) has the rules for the app and agents together, with examples.

- **Diagrams** whole: their Mermaid `text` and where each was found, as the app's export carries them.
- **Maps** whole: their place or coordinates, as `map`. The link is built by the server that shows one, so none is in the file.
- **Images and PDFs** by reference, not their bytes, which would fill an agent's context: `data` is null, and
  `reference` gives `journeyId`, `assetId`, `size`, `sha256` and `retrieve`, the tool that gives the bytes
  (`get_asset`). A reference works only on this server, while the original is there and unchanged. One whose file is
  missing from the server is there by its title, with neither.
- **`withFiles`** puts each image's and PDF's bytes in `data`, in base64, instead of a reference: the same file as the
  app's **Export journey**. It can be 20 MB, so it is for an agent that saves it to a file rather than reads it.
- **`forRepository`** gives the same file as the app's **Export for a repository**: each image and PDF with its
  bytes, in a stable order, with no reader's name or Visits.

An answer with files inside is sent piece by piece, so the server never holds the file whole.

`import_journey`, and Import in the app, take each image or PDF from `data` when the file carries it. Otherwise they read
it from the journey and Asset its reference names, and only there: that journey must be one the Person may read, and its bytes
must still be those the reference gives, checked as any supplied file is. Nothing else is fetched. When any file can't be
read, nothing is imported, and the answer names each one (`$.assets[n]`) and says to export from the app or with
`withFiles`, whose file carries every file, or to give each its bytes in `data`. A file with its bytes inside is often too large for an agent to
send, so import it in the app. An image or PDF with neither `data` nor `reference`, as its file was missing where the
journey was exported, is left out, and named in the answer under `assetsLeftOut`.

Searching the Sources the app holds, with any token while `Mcp:Sources` is on. Without it they aren't listed, and
calling one is refused with 403 `sourcesRefused`:

| Tool | Arguments | What it gives |
| --- | --- | --- |
| `list_sources` | | The Sources this token may search: `id`, `name`, `about`, `personal`, `explorable`, `presentations`, `includes` and `perMinute` |
| `browse_source` | `source`, `parent` | An explorable Source's items, as the start page browses them: `key`, `name`, `kind`, `detail`, `hasChildren`, `link`, `path`, `line` |
| `search_sources` | `query`, `sources`, `journeyId`, `conceptId`, `within`, `maxCharacters` | For each Source asked, its Passages best first, or its `failure` (`Unreachable`, `TooSlow` or `Limited`) |

- **Which Sources.** Only those the app holds: a Zotero library, Plex, folders on the server's disk (of code, nothing
  else) and trusted MCP servers. Public Sources, such as Wikipedia, the Kentico docs and trusted websites, aren't
  offered: an agent reaches them itself. Personal Sources, and folders, only with a token made with `ownSources`,
  and only those its Person may use in the app. A Source's key, token, path or address is never given.
- **What a search asks.** The `sources` named, else the journey's when `journeyId` is given, else the Person's default
  Sources, else every one the token may search. `conceptId` searches as writing that Concept would: within the item it
  or its nearest ancestor is tied to, and with the journey's goal. `within` is an item's key from `browse_source`, with
  `sources` naming its one Source. `maxCharacters`, 2,000 to 24,000 and 12,000 if left out, is shared between them.
- **What it gives.** Each Passage as the schema has it (`source`, `title`, `heading`, `text`, `locator`, `itemKey`,
  `byline`, `handle`, `presentation`, `retrievedAt`), with the `link` the server builds from its ids, and a `ref`.
- **Citing.** In `add_section` or `revise_section`, a Passage can be `{ ref, number }`, and the server fills in the rest as the Source gave it. A ref works for an hour, for the token that searched only,
  and is forgotten on restart; an unknown or spent one is a `journeyInvalid` problem at its path. The agent may cite a
  result by its own fields instead.
- **PDFs the journey keeps** aren't among them: `search_document` searches one, with any token, whether or not
  `Mcp:Sources` is on. Its refs work the same way.
- **Limits.** Over a Source's agent searches a minute, the search answers 429 `sourceLimit`, naming it, with
  `retryAfter` in seconds, and counts none of the Sources asked. Search the others without it, or wait.

## Writing Diagrams

In a Section written with add_section or revise_section, explain the idea in prose and put a simple Diagram
in its own closed Mermaid fence. Keep citations outside the fence. The normal Section text is all you send.

````markdown
```mermaid
flowchart LR
    Client[React client] --> API[Journey API]
    API --> DB[SQLite]
```

```mermaid
sequenceDiagram
    Reader->>Lapillos: Explore
    Lapillos-->>Reader: Explanation
```

```mermaid
timeline
    title Crisis of the Third Century
    235 : Severus Alexander assassinated
    284 : Diocletian becomes emperor
```
````

Use one arrow or event per line. Flowcharts accept LR, TD or TB with simple rectangular nodes. Start IDs with
an ASCII letter and use letters, digits and underscores. Use short plain labels. Links, directives, styling,
HTML and other Mermaid features fall back to source. Keep each block within 4,000 characters, with up to 32
lines after the heading and at most 200 characters per line.

## Extracting Diagrams

An agent keeps Inline Diagrams that are already in a journey's text as Diagram Assets, by the same operation as Save as
Asset in the app ([ADR 0024](adr/0024-diagrams-and-journey-assets.md)): no model is asked, and the Section, its text and
its Version stay as they are. Each Asset is linked with the Concept it was found in, and records where it was found and who
wrote that Section.

- **Finding them.** `list_diagrams` gives a Concept's completed Mermaid fences in order, from its current Sections, 100 at
  most from `skip`: ask again with `skip` to read on.
  `supported` says whether the app draws one, within 4,000 characters as it stands; only those are kept, and only they
  have a `kind`, such as Flowchart. A fence longer than 4,000 characters is listed without its `text`. `assetId` is there once one is kept.
- **Keeping them.** `extract_diagrams` takes either `diagrams`, at most 50 of `{ sectionId, at, text, title }` as
  `list_diagrams` gives them, with `title` optional, or `conceptId`, for the first 50 Diagrams in that Concept's current
  text, with `more` true when it has others: name those in `diagrams`. It
  needs a write token, or is refused with 403 `writeRefused`, and the right to change the journey, as the other write tools do.
- **What it answers.** `{ saved, alreadySaved, diagrams, more }`, with one entry for each Diagram, in the order asked: its
  `sectionId`, `at` and `status`, with its `asset` when it was kept now or before. `status` is `saved`, `alreadySaved`
  (kept before: the Asset is the one it became), `stale` (the Section has no such Diagram there now: list again),
  `notSupported`, `sectionNotFound`, `full` (the journey keeps 50 Assets at most) or `locked` (another Person locked the
  journey just after the request was let in, so nothing new was kept: ask again once it is unlocked). With `conceptId`, a
  Diagram whose Section stopped being current, as when the Concept was written again meanwhile, is `stale`.
- **All at once.** The new Diagrams of one request are saved together, so if saving fails, none was kept and asking again
  is safe.
- **Asking again.** Keeping the same Diagram again answers `alreadySaved` with the same Asset, so an agent that lost an
  answer just asks again. A Diagram with the same text elsewhere, even in the same Section, is another one.
- **Across a journey.** Read the map with `get_journey`, then call `list_diagrams` for each Concept with text, choose,
  and keep the chosen with `extract_diagrams`. To keep everything, call `extract_diagrams` with each `conceptId`. Where it
  answers `more`, read the rest with `list_diagrams` and `skip`, and name them in `diagrams`. A `full` Diagram leaves the
  others to try: a smaller one may fit, and one kept before is still `alreadySaved`. `list_assets` then gives what the
  journey holds.

An agent's `add_section` and `revise_section` keep the new Section's Diagrams as Assets by themselves when its Person
has turned on [Keeping Diagrams as you write](using-the-app.md#keeping-diagrams-as-you-write). Its answer doesn't say
so: `list_diagrams` gives each Diagram's `assetId` once kept, for a token that may read the Asset.

## The journey schema

`docs/journey.schema.json` is made from the types an import reads, and a test checks that it is the same as the app's.
After changing the journey file, write it again with:

```sh
LAPILLOS_WRITE_SCHEMA=1 dotnet test --filter JourneySchemaTests
```

## Not yet

- The limits on writing calls at once and calls an hour, as for writing in the app.
- OAuth sign-in for agents, in place of tokens.
- Writing that runs the app's model, such as Explore, from an agent: likely never, as in ADR 0019.
