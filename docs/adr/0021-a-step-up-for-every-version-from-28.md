# A step up for every version from 28, run from EF Core's migrations

Accepted, 16 December 2026. Amends the last line of [ADR 0002](0002-one-version-for-database-and-journey-files.md).

Lapillos runs on Fly with invited People, on a database of version 28. Until now a change that raised the version left
a database no build could use, and deleting or renaming it lost the People, their invites, sessions and passkeys, the
record of costs and the journeys not exported. From version 28 the database is kept.

- **Every version from 28 comes with a step up from the one before.** A change that raises `DataVersion.Current`
  adds a step from the version before it, in `DatabaseUpgrades.BuiltIn`. A test fails while one is missing. Versions
  before 28 get none: the database on Fly is the first to keep. `Database__WhenUnsupported` stays unset on Fly, so a
  build with no way up holds rather than deletes.
- **A step sees no EF Core model.** `LapillosDb` is always the newest model, so a step from 30 to 31, run in a chain
  from 28, would ask for columns that aren't there yet. A step, a `DatabaseStep`, is given a `SqliteConnection` to the
  copy and the transaction it runs in, and reads and writes rows with plain SQL and records of its own. One class per
  step, named for the versions it joins, such as `Upgrade28To29`, in `src/Lapillos/Upgrades`.
- **EF Core writes the SQL that changes the tables.** Each version from 29 adds a migration of its own beside the
  ones before, instead of one migration replaced on every change, and a step runs that migration's SQL with
  `MigrateAsync`, which asks EF Core for its script (`IMigrator.GenerateScript`, without a transaction of its own) and
  runs it in the step's transaction. A new database runs the same migrations with `Database.MigrateAsync`. So an
  upgraded database and a new one are made by the same statements, and SQLite records the same tables for both, to the
  letter: the hash of the tables the version test keeps (`Layouts`) holds for both, and a test checks it. Changes to
  the data alone, such as filling a new column from an old one, are SQL written by hand in the step, or C#.
  `user_version` is still the number the server goes by; EF Core's history only follows it.
- **Each step commits by itself.** It runs in a transaction with foreign keys off, as SQLite asks for a table that is
  made again; before it commits, `PRAGMA foreign_key_check` must find nothing, and the version it reaches is stamped
  in the same transaction. The steps run on a copy, which replaces the database only once all have worked.
- **A failed upgrade holds the server, whatever `Database:WhenUnsupported` says.** The copy is deleted, the database
  is as it was, and the server holds as for a database it can't use, with the step that failed and why in
  `GET /api/database`, so the download and the choices still work. The database is one a build with the step fixed
  can read, so the setting never deletes or renames it. A restart tries again. Before, the exception stopped the server,
  and Fly restarted it again and again.
- **Each version from 28 is kept as a test database, in text** (`tests/Lapillos.Tests/Databases/v28.sql`): the tables
  as SQLite records them, and a few rows standing for each kind: a journey with a Chat and a Highlight, a Person with
  a passkey and a session, the record of costs. CI can't make an old database, as the code that made it is gone. A
  test builds each, runs the steps up, checks that the tables match a new database's and that every row came through,
  and starts the server on it. When the version is raised, a test writes the new version's file from the one before,
  upgraded, so raising the version stays one step.
- **The database before each upgrade is kept, named apart, and old ones are cleared.** It is set aside as
  `lapillos-v28-<time>Z-before-upgrade.db`, so that one the reader renamed is never cleared. Once the server has
  started, all but the newest `Database:KeepBeforeUpgrade` go, 3 if not set and at least 2: the disk on Fly is 1 GB,
  and an upgrade needs room for two. Started isn't proof an upgrade was right, as a wrong data step may show days later,
  so [copies off Fly](../backups.md) are the longer guard.

## Considered

- **SQL written by hand for every step.** Nothing to learn beyond SQLite, but SQLite's table rebuilds (make the new
  table, copy, drop, rename) are the step most easily got wrong, and EF Core already writes them. The tables SQLite
  records would differ in their text from a new database's, made by EF Core, so the version test's hash couldn't tell a
  right upgrade from a wrong one, and a looser comparison would be needed.
- **EF Core's own `MigrateAsync` on the copy.** It would run the migrations and nothing else: no data steps between
  them, no stamp of each version, and a step that runs against the newest model. The steps keep the order and the
  stamping, and take only the SQL from EF Core.
- **Watching an upgrade, with a third state of the gate, `upgrading`.** It would let the server listen before the
  steps run, so the web app could show progress. A small database upgrades in seconds, and this isn't nearly free:
  the server would listen before its database is ready, and `/health` would have to say not ready meanwhile. It stays
  in [Ideas](../ideas.md#watching-an-upgrade).

## Consequences

- `20261216012159_CreateJourneys` is the migration the database on Fly was made by. It is never replaced again, and
  a change to the tables adds a migration instead: `dotnet ef migrations add Version<n>`, as in
  [Development](../development.md#changing-what-is-stored).
- A version raise is: the change, its migration, its step, the new hash in `Layouts`, and the new test database the
  test writes.
- A step that fails leaves the deployed server held, not down: the logs and `GET /api/database` say which step and why.
