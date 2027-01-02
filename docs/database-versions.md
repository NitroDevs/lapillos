# Database versions

The database and the journey files Lapillos exports carry one version number, which goes up whenever what is stored
changes. This build reads and writes version **50**. The number goes on from the journey file's own versions, 5 to 7, so
a file exported before keeps meaning what it did.

- **The database** carries it in SQLite's header, as `PRAGMA user_version`. A new database is stamped with it.
- **A journey file** carries it as `"version"`. An import reads files of version 5 to 50, and refuses others, saying
  which versions this build reads.

Version 29 lets a Bridge end on a Concept ([ADR 0020](adr/0020-bridges-between-two-concepts.md)). Version 30 keeps
Assets with a journey, each linked with the Concepts it supports ([ADR 0024](adr/0024-diagrams-and-journey-assets.md)):
their rows are in the database, and their files in a folder beside it, as in
[Where the journeys are kept](hosting-at-home.md#where-the-journeys-are-kept). Version 31 keeps Diagram Assets, with
their Mermaid text and where each was found, in the database and the journey file
([Diagram Assets](using-the-app.md#diagram-assets)). Version 32 keeps each Person's choice to keep their Diagrams as
Assets as they write ([Keeping Diagrams as you write](using-the-app.md#keeping-diagrams-as-you-write)), in the database
only. Version 33 keeps which Section each was carried from, unchanged, into a new Version, so that a Diagram kept
from it is found from each copy ([Diagram Assets](using-the-app.md#diagram-assets)), in the database only. Version 34
keeps PDFs as Document Assets ([Document Assets](using-the-app.md#document-assets)), in the journey file only: the
database keeps them in the rows and folder images are kept in, so its tables are as they were. A version 34 file
may also name an image or PDF by a reference to where its file is, as an agent's export does
([Assets in an agent's export](mcp-server.md#assets-in-an-agents-export)). Version 35 keeps Diagrams from a Person's
Chat as Diagram Assets whose origin is Chat ([Chatting about a Concept](using-the-app.md#chatting-about-a-concept)), in
the database and the journey file, in the tables of 34. Version 36 keeps the web pages readers
add to a Concept ([Pages added to a topic](using-the-app.md#pages-added-to-a-topic)), in both. Version 37 keeps the
names of the Concepts merged into each Concept ([Merging two Concepts](using-the-app.md#merging-two-concepts)), in both:
one merged away before it isn't remembered so. Version 38 keeps Chats about a whole journey, the topics their replies
suggest, how many topics a reply was written without, and the reply a Loose topic was kept from
([Chatting about the whole journey](using-the-app.md#chatting-about-the-whole-journey)), in the database only. Version 39 keeps
places as [Map Assets](using-the-app.md#map-assets), in both. Version 40 keeps which
journeys their owners put on the [Public list](sign-in-and-sharing.md#the-public-list), in the database only. Version 41 keeps
the [plan](using-the-app.md#write-an-approved-plan) a journey is being written from, in the database only, and whether a
Passage is [an agent's paraphrase](mcp-server.md#citing-pages-on-the-web), in both. Version 42 keeps each Concept's Dated
Events and each journey's Eras ([Dating a journey](mcp-server.md#dating-a-journey)), in both. Version 43 lets a Concept be tied to a
film, show, person or the like ([Films and TV](sources.md#starting-from-a-film-show-or-person)), in both, in the tables of 42.
Version 44 keeps Wikipedia link checks on [Bridge Hops](using-the-app.md#loose-topics-and-bridges) in both.
Version 45 adds Hop assessments to both and the administrator’s runtime settings to the database only.
Version 46 keeps what each Person asks [their own agent](explore-with-your-own-agent.md) for, in the database only.
Version 47 adds the words and PDF choices of a Question and when an agent wrote for an Ask.
Version 48 ends [what was personal within a journey](adr/0045-a-journey-is-private-or-public.md), in both, and the agent
tokens that were promised less than the whole of one.
Version 49 keeps which part of a text an Ask makes a topic of, and that topic
([ADR 0046](adr/0046-asks-about-a-topics-text.md)), in the database only.
Version 50 keeps the Bridge an Ask is for, and the one the agent built
([ADR 0048](adr/0048-agents-build-bridges-when-asked.md)), in the database only. A version 28 database, the one first deployed, is upgraded to it, as
in [Upgrades](#upgrades).

## When the database is from another version

When the server starts, it reads the version from the database file's header, without opening the database:

| The file | What the server does |
| --- | --- |
| Missing or empty | Makes a new database, of version 50 |
| Version 50 with matching migrations | Uses it |
| An older version this build can upgrade with matching migrations | Upgrades a copy, then puts it in place and keeps the one before beside it, as in [Upgrades](#upgrades) |
| No version (made before versions), older with no upgrade, newer, or not a database | Leaves it exactly as it is, and waits for you to choose |
| One whose upgrade failed | Leaves it exactly as it is, and waits for you to choose, as in [Upgrades](#upgrades) |
| Version 28 through this build's current version with mismatched or unreadable migration history | Leaves it exactly as it is, and waits for you to choose, as in [Another build's migrations](#another-builds-migrations) |

While it waits, the web app is still served, and asks what to do: any page of it says what is wrong with the database,
its file, size and when it last changed, and offers to download a copy, keep it and start a new one, or delete it and
start a new one. Deleting asks again first. Every request to `/api` is answered with 409 and the code
`databaseVersionUnsupported`, except the four below. Nothing else happens either: no AI provider is called for
writing, and no [copy of the database](backups.md) is made.

There are two choices, each starting a new, empty database:

- **Delete it.** The old database is gone, with its journeys and the record of what the AI cost.
- **Rename it.** The old database is kept beside the new one, as `lapillos-v<version>-<date>-<time>Z.db`, in UTC, such
  as `lapillos-v7-20261213-054634Z.db`, with its `-wal` and `-shm` files if it has them. A file that isn't a database is
  named `lapillos-unreadable-…`. Nothing reads it again, but a build of the version that made it can: point that build
  at it with `--Database:Path` to export its journeys, then import them here.

- **Download a copy.** The database as it is, zipped with its `-wal` and `-shm` files if it has them, named as a
  renamed one would be, such as `lapillos-v7-20261213-054634Z.zip`. It changes nothing, so it can come before either
  choice. On a server elsewhere, such as Fly, it is the easy way to keep the database: a renamed one stays on the
  server's disk.

Neither touches the folder of journeys' Asset files beside it, `lapillos-assets`: a new database starts with none of
its own, and the files of the old one's journeys stay there until deleted by hand.

Either way, you can only export journeys from a database with a build that reads it. If you want to keep some, export
them before you start the new build, or rename the old database rather than delete it.

## Upgrades

From version 28, the first database kept, every build that raises the version can upgrade a database of every version
from 28 ([ADR 0021](adr/0021-a-step-up-for-every-version-from-28.md)). The server runs a step for each version in turn
on a copy of the database, `lapillos.db.upgrading`, each in a transaction that also stamps the version it reaches. Only
once all have worked does the copy take the database's place. The database as it was is kept beside it, as
`lapillos-v<version>-<date>-<time>Z-before-upgrade.db`, such as `lapillos-v28-20261220-091502Z-before-upgrade.db`.

When the server has started, it deletes all but the newest three of those, with their `-wal` and `-shm` files, and of
those named `-before-restore`, which [a backup put back from the app](backups.md#putting-one-back-from-the-app) replaced. The
setting `Database:KeepBeforeUpgrade` (`Database__KeepBeforeUpgrade`) keeps another number, at least 2, as the server
won't start with fewer: an upgrade needs room for two databases on the disk, and Fly's is 1 GB. A database renamed by
the choice below is never deleted this way, as its name doesn't end in `-before-upgrade`. Backups off the server, as in
[Backups](backups.md), are the longer guard: a wrong upgrade may show only days later. An admin can also download a
backup from the app's Menu just before deploying an upgrade.

An upgrade needs free space for a second copy of the database, and more while it runs: a step that makes a large table
again writes that table anew beside the old one, inside the copy. Room for three times the database is plenty.

If the server stops between the last two moves, there is no database under its own name for a moment, only the finished
copy and the one kept from before. The next start puts the copy in place, and says so in the logs. When there is only a
`-before-upgrade` database, as after someone deleted the other by hand, the server starts a new one and the logs name the
one that is there: to use it, stop the server and rename it to `lapillos.db`.

If a step fails, the copy is deleted and the database is left as it was. The server then waits, as for a database it
can't use, whatever `Database:WhenUnsupported` says: the database is one a build with the step fixed can read. The
status says which step failed and why, under `upgradeFailure`, and the logs say the whole error. A restart tries
again; the next build, with the step fixed, upgrades it.

## Another build's migrations

A version number is set when a branch merges, and a branch that merges after another renumbers its version. So a build
of a branch can stamp a database with a number that `main` later gives to other tables. For versions 28 through 33,
the server checks EF Core's history (`__EFMigrationsHistory`) before using or upgrading the database. It expects
exactly the migrations this build has for that version. Each migration's id includes the time it was made, so two
branches using the same version can be told apart. Nothing is written beside the database to read it.

If they differ or the history can't be read, the server leaves the database as it is and waits, whatever
`Database:WhenUnsupported` says. It may be the only copy of a branch's work. The status's `problem` is
`otherMigrations`. Open **Migration details** on the database screen to see the recorded and expected migrations
or the read error. If another branch made the database, try the build that last used it.
Otherwise download, rename or delete it, as above. Run a branch's build on a database of its own, such as
`data/agent.db`, never on one you keep.

### On a server with nobody to ask

On Fly, or at home with Docker Compose, the server can choose by itself when it starts, with the setting
`Database:WhenUnsupported` (`Database__WhenUnsupported` in the container's settings):

| Value | What happens |
| --- | --- |
| `Hold` | The default. It waits for someone to choose, as above |
| `Rename` | Renames the old database and starts a new one |
| `Delete` | Deletes the old database and starts a new one |

Either way, the logs say what it found and what it did, and `GET /api/database` says it under `replaced`. The server
won't start with any other value. This setting never replaces a database of a version the server can use or upgrade,
even if the migration check or upgrade fails. A newer version skips the migration check. **`Delete` deletes a newer
database.** Leave the setting unset on Fly so the server waits for a decision.

## The api, for the web app

| Request | What it does |
| --- | --- |
| `GET /api/database` | The database's status, held or not |
| `GET /api/database/copy` | The held database, zipped as it is. `409` with `databaseNotHeld` when the server uses it |
| `POST /api/database/delete` | Deletes the held database and starts a new one |
| `POST /api/database/rename` | Renames the held database and starts a new one |

The two choices need the database's file name, as the status gives it, in the body: `{ "confirm": "lapillos.db" }`.
They go through the same checks as the rest of the api: requests from other sites' pages are refused, and with
[Access](security.md#access-checked-by-the-server-too) on, so is anyone it didn't let in. With sign-in on, the three need the code the
server prints in its log when it holds the database, as in
[Sign-in and sharing](sign-in-and-sharing.md#while-the-database-is-held).

The status:

```json
{
  "state": "held",
  "file": "lapillos.db",
  "version": 0,
  "supportedVersion": 21,
  "problem": "unstamped",
  "message": "The database lapillos.db was made by Lapillos before databases had a version, and this build reads only version 21.",
  "size": 1236992,
  "modifiedAt": "2026-12-13T04:52:54Z",
  "replaced": null,
  "codeRequired": false,
  "upgradeFailure": null
}
```

- `state`: `held`, or `ready` when the server uses the database. When ready, `version` is 21 and `problem`, `message`,
  `size` and `modifiedAt` are null.
- `version`: the version in the file. 0 for a database made before versions, null for a file that isn't a database.
- `problem`: `unstamped` (made before versions), `older` (with no upgrade), `newer` (made by a newer build),
  `upgradeFailed` (its upgrade failed), `otherMigrations` (mismatched or unreadable migration history), or
  `unreadable` (not a database).
- `upgradeFailure`: when the upgrade failed, `{ "step": 28, "reason": "…", "at": "2026-12-20T09:15:02Z" }`: the version
  the failed step starts from, the first line of the error, and when. Null otherwise.
- `message`: the same, said for the reader.
- `codeRequired`: true while the database is held with sign-in on, when the three choices need the code from the
  server's log.
- `replaced`: once a database has been deleted or renamed since the server started, what happened:
  `{ "action": "renamed", "version": 0, "problem": "unstamped", "renamedTo": "lapillos-v0-20261213-054634Z.db",
  "at": "2026-12-13T05:46:34Z", "atStartup": false }`. `action` is `deleted` or `renamed`, `renamedTo` is null when
  deleted, and `atStartup` is true when `Database:WhenUnsupported` chose.

Every refusal is JSON with a `code` and a `message`:

| Status | `code` | When |
| --- | --- | --- |
| 409 | `databaseVersionUnsupported` | Any other request to `/api` while the server waits. The body also has the status, as `database` |
| 400 | `confirmationRequired` | A choice whose `confirm` isn't the database's file name |
| 409 | `databaseNotHeld` | A choice while the server is using its database: it is never deleted or renamed this way |
