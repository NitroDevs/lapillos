# Saving Knowledge Journeys: viability report

Researched 12 December 2026, against commit `4657ad5`. "Verified" means read in the linked source or in this
repo's code. Everything else, including all effort estimates, is judgement.

## Verdict

**Viable, with medium effort.** Make the server the owner of every Knowledge Journey. Store them in one SQLite
file through EF Core 11, and use SQLite's built-in FTS5 for search. Let generation finish on the server even
when the browser goes away.

| Step | Contents | Rough effort |
| --- | --- | --- |
| 1. Come back later | Server-owned journeys, recent list, links, all timestamps | Medium, 3 to 5 days |
| 2. Find and keep safe | Search, delete, export, scheduled backup | Small to medium, 2 to 3 days |
| 3. Show age | Dates on the card, an Age view on the map | Small, about a day |

Two facts make this easier than it looks:

- **Nobody edits text.** A journey only changes through a few commands: start, explore, "Tell me more", "More
  topics", open. Each can be saved as it happens, so there is no autosave to build and very little to conflict.
- **Positions need no storage.** `layout.ts` computes the arrangement from the tree, so restoring the right
  fields restores the map.

## The first slice

Start a journey, close the browser mid-sentence, then open the same journey on another device with the text
finished.

It includes:

- The journeys, Concepts, sections and Cross-links tables below, with owner and every timestamp. Dates cannot be
  filled in later, so record them now even though nothing shows them yet.
- A recent-journeys list on the start page, and an address per journey: `/journeys/{id}?concept={conceptId}`.
- The journey rules moved from `journey.ts` to the server: one explored Concept per name, side and tone, and
  building the prompt's route and "on the map" lists.
- Generation that outlives the request, and a browser that refetches instead of showing "The connection dropped".

It leaves out search, delete, export, age display, refresh, sign-in, Sources and offline use. Until step 2, a
backup is a copy of the database file made while the app is stopped.

**The cheaper alternative** is the browser sending its whole map to the server as one JSON document, about a day's
work. I advise against it. It still loses text when a phone disconnects, two devices overwrite each other's maps,
and search would replace most of it.

## Why this design

### The server holds the truth

Browser storage cannot serve several devices, and it is not safe as the only copy. By default it can be evicted,
and Safari deletes script-created data after seven days of browser use without interaction with the site when
cross-site tracking prevention is on ([MDN](https://developer.mozilla.org/en-US/docs/Web/API/Storage_API/Storage_quotas_and_eviction_criteria)).
Keep only device preferences there, such as scroll position. An offline copy is a separate feature that nobody has
asked for.

### Generation continues without the browser

Today the endpoint passes the request's cancellation token to the AI call, so leaving stops the writing. That token
is ASP.NET Core's [signal that the request was aborted](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/use-http-context?view=aspnetcore-11.0#requestaborted).
On phones this will be common: browsers [freeze hidden pages, including their fetch callbacks, and may discard them](https://developer.chrome.com/docs/web-platform/page-lifecycle-api).

The simplest safe design:

1. A singleton on the server keeps a list of what is being written, with the text so far. It uses its own
   time limit (say three minutes) instead of the request's token.
2. The browser that asked still gets the live stream.
3. Any other browser, or the same one after a reload, gets the text so far from `GET /api/journeys/{id}`. It asks
   again every second or two while something is Loading.

**Do not save text while it streams.** Save once when the text completes, and again when the summary, Related Topics
and Cross-links arrive. A server crash then loses at most one unfinished text. Because Loading exists only in
memory, that Concept is simply Unexplored after a restart, which is what CONTEXT.md already prescribes.

### SQLite

| | SQLite | PostgreSQL | JSON files |
| --- | --- | --- | --- |
| Simplicity now | One file, nothing to run | A server to run locally and online | Simplest to start |
| Hosting needs | One instance with a persistent local disk | A database service, usually paid | Same as SQLite |
| Backup | One command gives a safe copy | `pg_dump`, or the host's service | Copy a folder |
| Search | FTS5, included | Very good, included | Build it yourself |
| Several users | Fine for an invited group | Fine, and for several app instances | Weak: no transactions or constraints |

SQLite's authors say sites under [100,000 hits a day](https://www.sqlite.org/whentouse.html) should work fine, and
call that conservative. It allows one writer at a time, and here each explored Concept needs only a few short
writes. **Move to PostgreSQL when you need more than one running app instance, not when you invite people.**

That move would mean a different EF Core provider, new migrations, a rewritten search query and copying the data.
PostgreSQL's search is a fair match when the time comes: it has weighting, ranking, excerpts and a
[query parser that accepts raw user input](https://www.postgresql.org/docs/current/textsearch-controls.html).

Verified for .NET 11:

- .NET 11 was released on 10 November 2026 and is [supported until 14 November 2028](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core).
- The EF Core SQLite package is at [11.0.1](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite/11.0.1),
  and the [PostgreSQL provider](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/11.0.0) has an 11.0.0 release.
- A rare corruption bug in write-ahead logging (WAL) mode is [fixed in SQLite 3.51.3](https://www.sqlite.org/wal.html). The
  [bundle](https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3/3.0.5) EF Core 11.0.1 uses declares SQLite 3.53.4, so it has the fix.
- Microsoft documents that bundle as [including FTS5](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/custom-versions).

### EF Core, with raw SQL for search only

| | For | Against |
| --- | --- | --- |
| EF Core | Migrations, change tracking, a route to PostgreSQL | Largest dependency |
| Dapper | Small and clear | No migrations, hand-written SQL for each store |
| Raw ADO.NET | Fewest packages | All mapping and schema upgrades by hand |

The concrete reason for EF Core is migrations. The schema will change (Sources, refresh), and breaking changes stop
being free once the file holds journeys you care about. Four traps to know:

- Store times as UTC `DateTime`. EF Core cannot sort or compare `DateTimeOffset` in SQLite
  ([limitations](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/limitations)).
- Some migrations rebuild a table by dropping it (same page), and [dropping a table deletes its triggers](https://www.sqlite.org/lang_droptable.html).
  So update the search index from C# in the same transaction, not with triggers.
- SQLite has no asynchronous I/O, so [async calls run synchronously](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async).
  This is harmless at this size.
- Applying migrations at startup is [acceptable for simple deployments](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying#apply-migrations-at-runtime).
  If the process is killed midway, a leftover lock row can block the next start until it is deleted.

## Proposed schema

"Today" marks what `journey.ts` already has.

```sql
CREATE TABLE journeys (
  id              TEXT PRIMARY KEY,   -- new: GUID, used in the address
  owner_id        TEXT NOT NULL,      -- new: 'me' until there is sign-in
  started_at      TEXT NOT NULL,      -- new
  updated_at      TEXT NOT NULL,      -- new: content changed. Opening does not count.
  last_concept_id INTEGER             -- in Canvas.tsx today, as activeId
);
CREATE INDEX ix_journeys_recent ON journeys(owner_id, updated_at);

CREATE TABLE concepts (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,  -- today, but restarts at c1 on every page load
  journey_id   TEXT NOT NULL REFERENCES journeys(id) ON DELETE CASCADE,
  parent_id    INTEGER REFERENCES concepts(id) ON DELETE CASCADE,  -- today: the Connection
  name         TEXT NOT NULL,         -- today
  name_key     TEXT NOT NULL,         -- new: trimmed and lower-cased by the server
  why          TEXT NOT NULL,         -- today
  summary      TEXT NOT NULL,         -- today
  side         INTEGER NOT NULL,      -- today
  tone         INTEGER NOT NULL,      -- today
  suggested_at TEXT NOT NULL,         -- new: when it appeared as a Related Topic
  explored_at  TEXT,                  -- new: empty means Unexplored
  opened_at    TEXT                   -- today, as the opened flag
);
CREATE UNIQUE INDEX ux_concept_once ON concepts(journey_id, name_key) WHERE explored_at IS NOT NULL;
CREATE UNIQUE INDEX ux_one_root     ON concepts(journey_id) WHERE parent_id IS NULL;

CREATE TABLE sections (
  id         INTEGER PRIMARY KEY AUTOINCREMENT,
  concept_id INTEGER NOT NULL REFERENCES concepts(id) ON DELETE CASCADE,
  position   INTEGER NOT NULL,        -- today: the array order
  text       TEXT NOT NULL,           -- today
  model      TEXT NOT NULL,           -- new: which model wrote it
  written_at TEXT NOT NULL,           -- new
  UNIQUE (concept_id, position)
);

CREATE TABLE cross_links (
  id         INTEGER PRIMARY KEY AUTOINCREMENT,
  journey_id TEXT NOT NULL REFERENCES journeys(id) ON DELETE CASCADE,
  from_id    INTEGER NOT NULL REFERENCES concepts(id) ON DELETE CASCADE,  -- today
  to_id      INTEGER NOT NULL REFERENCES concepts(id) ON DELETE CASCADE,  -- today
  label      TEXT NOT NULL,           -- today
  created_at TEXT NOT NULL,           -- new
  UNIQUE (from_id, to_id)
);

-- Step 2. One row per explored Concept; rowid = concepts.id; body = all its sections.
CREATE VIRTUAL TABLE concept_search USING fts5(
  name, summary, body, tokenize = "porter unicode61 tokenchars '+#'");

-- Later, with outside sources. Provisional: the parallel research should settle the fields.
CREATE TABLE sources (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,
  section_id   INTEGER NOT NULL REFERENCES sections(id) ON DELETE CASCADE,
  url          TEXT NOT NULL, title TEXT NOT NULL, licence TEXT, retrieved_at TEXT NOT NULL
);
```

I ran this schema, without `sources`, in a throwaway in-memory database using Node's SQLite 3.54.1. The uniqueness rule,
deletion and the search query worked. I did not run it through EF Core or the .NET bundle.

**Deliberately not stored:** `busy` and `error`, which belong to a running request; the Loading status; and stone
positions, camera, zoom and the Back trail. After a restore, Back starts empty.

**Restoring the map faithfully.** These come from reading the code:

- Keep Concept ids stable. Each stone's shape and small offset are computed from its id. The server should send ids
  as text such as `c123`, returned in id order, because sibling order sets vertical position.
- Store `side` and `tone`. They depend on how many siblings existed at the time, so recalculating could move or
  recolour branches.
- Canvas starts its camera at the root. Opening at the last Concept read needs one camera move on load.

**Several users.** Only `journeys` needs an owner, since everything else hangs off a journey. Every request must load
the journey by id and owner together, and check that the Concept belongs to it. EF Core's
[query filters](https://learn.microsoft.com/en-us/ef/core/querying/filters) can apply the owner automatically, but
the raw search SQL must include it explicitly. Sharing one journey between people would need more than this.

## Search

**Keyword search is enough.** FTS5 gives ranking with per-column weights, excerpts, English word stems and prefixes
([FTS5](https://www.sqlite.org/fts5.html)). Weight name above summary above text.

A result is a **Concept**, not a journey: its name, an excerpt, its route ("Roman concrete > Volcanic ash"), the
journey and its age. Choosing it opens `/journeys/{id}?concept={conceptId}`, with that card centred and its path
visible. Searching within a journey uses the same endpoint with a journey id, and dims the stones that do not match.
Leave Related Topics that were never explored out of the index, or they will swamp the results.

Three details the test exposed:

- Raw input such as `C++` is an FTS5 syntax error, so quote every word.
- Without the `tokenchars` setting above, `C++` matches every word starting with "c".
- Deleting a Concept does not delete its search row. The code must do that.

**Semantic search: not now.** Cost is not the obstacle. At [$0.02 per million tokens](https://developers.openai.com/api/docs/models/text-embedding-3-small),
embedding 10,000 Concepts of about 500 tokens costs roughly $0.10. At the default
[1,536 dimensions](https://developers.openai.com/api/docs/guides/embeddings) they take about 60 MB. The cost is
complexity: a network call for each search, vectors to keep current, and results that are hard to explain. The
[sqlite-vec](https://github.com/asg017/sqlite-vec) extension also still warns of breaking changes. If keyword search
misses things, first have the existing AI call return a few alternative names for each Concept and index those.

## Age and refresh

Record when a journey started and last changed, when each Concept was suggested, explored and first opened, and when
each section was written and by which model.

- **Card:** extend the existing source line: "Written by AI on 3 March 2026".
- **Journey list:** "Started in March, updated 2 days ago".
- **Map:** nothing by default. An **Age** toggle, like the Cross-links one, swaps each stone's summary for
  "8 months ago". Avoid automatic "out of date" warnings: a text about photosynthesis does not expire.

**Refresh should wait.** Asking the same model again mostly gives different wording, not newer knowledge. It becomes
useful when the model changes or Sources arrive. It should then replace the text only after the new one is complete,
keep the old version for undo, and leave Connections, Cross-links and Related Topics alone.

## API

| Endpoint | Purpose | Step |
| --- | --- | --- |
| `POST /api/journeys` | Start one from a Concept name | 1 |
| `GET /api/journeys` | Recent journeys | 1 |
| `GET /api/journeys/{id}` | The whole journey, including text being written | 1 |
| `POST /api/journeys/{id}/concepts/{conceptId}/{explore, tell-me-more or more-topics}` | Today's event stream, now with ids | 1 |
| `PUT /api/journeys/{id}/last-read` | Marks a Concept opened and remembers the place | 1 |
| `GET /api/search?q=&journey=` | Search all journeys or one | 2 |
| `DELETE /api/journeys/{id}`, `GET /api/journeys/{id}/export` | Delete, export | 2 |

This replaces `/api/concepts/stream`. It also means the browser no longer sends prompt material, so an online
endpoint cannot be used as a general-purpose AI proxy so easily.

**Two devices.** The server accepts one request per Concept at a time. If a second device asks for something already
being written, it is told so and follows along. If two Related Topics with the same name are explored at once, the
first wins and the second becomes a Cross-link, as today. The last Concept read is simply the latest one. A device
refetches the journey when it returns to the foreground. No version numbers or merging are needed.

## Export, deletion and backup

- **Export:** one JSON file per journey, readable and complete. Add Markdown if you want to read it elsewhere, and
  import only when there is a need.
- **Deletion:** a whole journey, after confirmation, permanently. Copies stay in backups until those expire.
  Deleting a single Concept is a separate design question, because its branches go with it.
- **Backup:** a daily [`VACUUM INTO`](https://www.sqlite.org/lang_vacuum.html#vacuuminto), which makes a clean copy
  of a live database, then copy that file to another service and keep about 30. Never copy the live file alone:
  recent writes may still be in its [`-wal` file](https://www.sqlite.org/wal.html).
- **Restore:** stop the app, remove the old database with its `-wal` and `-shm` files, put the copy in place, start.
  Rehearse it once before relying on it.
- **If losing a day is too much:** [Litestream](https://litestream.io/tips/) copies changes about every second by
  default, at the price of a second process.

## What this requires of hosting and sign-in

1. **A persistent disk that is local to the machine, not a network share.** SQLite's WAL mode, EF Core's default,
   [does not work over a network filesystem](https://www.sqlite.org/wal.html). Azure App Service's persistent folder
   [is a network share](https://learn.microsoft.com/en-us/azure/app-service/operating-system-functionality), so it is a poor fit.
2. **Exactly one running instance**, with the old one stopped before a new one starts.
3. **No suspending the app the moment requests stop.** It needs a few minutes to finish writing.
4. **Streaming responses passed through unbuffered**, and room for an off-site backup.
5. **A stable user id from sign-in**, taken from the verified session and never from the browser's request.

If the chosen host cannot meet the first two, use PostgreSQL from the start. The rest of this design still holds,
though the third requirement remains.

## Risks

| Risk | Response |
| --- | --- |
| **The host loses or corrupts the only database file** (biggest) | The disk rules above, off-site backup, a rehearsed restore |
| Moving the journey rules from TypeScript to C# breaks map behaviour | Tests for names, side, tone and Cross-links before switching over |
| A deployment interrupts text being written | Accept it: the Concept returns to Unexplored and can be retried |
| Generation nobody is waiting for still costs money | Time limit per request; per-person limits before inviting others |
| A migration damages saved journeys | Take a backup before each upgrade |

## Decisions only you can make

1. **Should writing continue, and cost money, after you close the page?** I recommend yes. The design depends on it.
2. **How much could you stand to lose?** I assume up to a day. "Nothing" adds Litestream.
3. **Should deleting be permanent, or go to a bin first?** I recommend permanent, with confirmation.
4. **Will others have private journeys only, or share them?** I assume private. Sharing changes the owner design.
5. **Is it acceptable that search is tuned for English?** The word-stem rules are English only.

Glossary changes to agree when building: "section" and "owner" are missing from CONTEXT.md, which also still says
"local, single-user". Comments in `journey.ts` call a Cross-link a Connection, which the glossary advises against.

## Not verified

- That EF Core 11's bundled SQLite runs FTS5: documented, but the page predates this bundle version. Check it first.
- How the parallel hosting options handle disks, suspension and streaming.
- Real journey sizes. The 500 tokens per Concept is an estimate from the prompt's word limits.
- Microsoft's [EF Core 11 breaking changes page](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes)
  names an older bundle (2.1.12) than the package itself declares (3.0.5). I trusted the package.
