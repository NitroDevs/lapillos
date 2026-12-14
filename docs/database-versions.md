# Database versions

The database and the journey files Lapillos exports carry one version number, which goes up whenever what is stored
changes. This build reads and writes version **19**. The number goes on from the journey file's own versions, 5 to 7, so
a file exported before keeps meaning what it did.

- **The database** carries it in SQLite's header, as `PRAGMA user_version`. A new database is stamped with it.
- **A journey file** carries it as `"version"`. An import reads files of version 5 to 19, and refuses others, saying
  which versions this build reads.

## When the database is from another version

When the server starts, it reads the version from the database file's header, without opening the database:

| The file | What the server does |
| --- | --- |
| Missing or empty | Makes a new database, of version 19 |
| Version 19 | Uses it |
| An older version this build can upgrade | Upgrades a copy, then puts it in place and keeps the one before beside it, renamed as below. No build has an upgrade yet |
| No version (made before versions), older with no upgrade, newer, or not a database | Leaves it exactly as it is, and waits for you to choose |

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

Either way, you can only export journeys from a database with a build that reads it. If you want to keep some, export
them before you start the new build, or rename the old database rather than delete it.

### On a server with nobody to ask

On Fly, or at home with Docker Compose, the server can choose by itself when it starts, with the setting
`Database:WhenUnsupported` (`Database__WhenUnsupported` in the container's settings):

| Value | What happens |
| --- | --- |
| `Hold` | The default. It waits for someone to choose, as above |
| `Rename` | Renames the old database and starts a new one |
| `Delete` | Deletes the old database and starts a new one |

Either way, the logs say what it found and what it did, and `GET /api/database` says it under `replaced`. The server
won't start with any other value. A database it can use, or upgrade, is never touched by this setting.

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
  "supportedVersion": 19,
  "problem": "unstamped",
  "message": "The database lapillos.db was made by Lapillos before databases had a version, and this build reads only version 19.",
  "size": 1236992,
  "modifiedAt": "2026-12-13T04:52:54Z",
  "replaced": null,
  "codeRequired": false
}
```

- `state`: `held`, or `ready` when the server uses the database. When ready, `version` is 19 and `problem`, `message`,
  `size` and `modifiedAt` are null.
- `version`: the version in the file. 0 for a database made before versions, null for a file that isn't a database.
- `problem`: `unstamped` (made before versions), `older` (with no upgrade), `newer` (made by a newer build), or
  `unreadable` (not a database).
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
